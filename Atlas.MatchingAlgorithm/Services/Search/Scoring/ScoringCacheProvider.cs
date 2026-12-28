using System;
using System.Linq;
using Atlas.Common.Caching;
using LazyCache;
using LazyCache.Providers;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;

namespace Atlas.MatchingAlgorithm.Services.Search.Scoring;

/// <summary>
/// The cache of <see cref="ScoringCache"/>: one for each process, with a limit on the number of entries.
/// </summary>
/// <remarks>
/// <para>
/// The scoring results are not in the shared <see cref="IPersistentCacheProvider"/>, because that cache has no limit and
/// also holds the HLA Metadata Dictionary data. A separate cache with an entry limit keeps the memory of the scoring
/// results predictable, and keeps them from competing with the dictionary data.
/// </para>
///
/// <para>
/// The limit counts entries: each entry must have a size of 1. A cache with a size limit throws for an entry that has
/// no size.
/// </para>
///
/// <para>
/// At the limit, the cache does not keep a new entry, and it removes about 5 % of its entries on a background thread.
/// The caller still gets the calculated value. A result that is not kept costs one more calculation the next time.
/// </para>
///
/// <para>
/// The keys hold the HLA nomenclature version, so this is also an <see cref="IHlaVersionedCache"/>: the HLA Metadata
/// Dictionary cache invalidation clears the entries of a recreated version.
/// </para>
/// </remarks>
public interface IScoringCacheProvider : Atlas.Common.Caching.ICacheProvider, IHlaVersionedCache
{
}

/// <inheritdoc />
internal class ScoringCacheProvider : IScoringCacheProvider
{
    /// <summary>
    /// The cache that <see cref="Cache"/> is built over. Eviction by predicate needs to enumerate keys, which
    /// <see cref="IAppCache"/> cannot do.
    /// </summary>
    private readonly MemoryCache underlyingCache;

    public IAppCache Cache { get; }

    internal int Count => underlyingCache.Count;

    public ScoringCacheProvider(int maximumEntries, ISystemClock clock = null)
    {
        if (maximumEntries < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumEntries),
                maximumEntries,
                "The scoring cache must be able to keep at least one entry.");
        }

        underlyingCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = maximumEntries, Clock = clock });
        Cache = new CachingService(new MemoryCacheProvider(underlyingCache));
        ScoringStageTimings.ScoringCacheEntryCount = () => underlyingCache.Count;
    }

    /// <inheritdoc />
    public void RemoveWhere(Func<string, bool> keyPredicate)
    {
        // Materialised before removing: the keys are a live view of the cache, and removing while enumerating it
        // is not something MemoryCache promises to support.
        var keysToRemove = underlyingCache.Keys
            .OfType<string>()
            .Where(keyPredicate)
            .ToList();

        foreach (var key in keysToRemove)
        {
            Cache.Remove(key);
        }
    }
}
