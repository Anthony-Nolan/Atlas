using System;

namespace Atlas.Common.Caching;

/// <summary>
/// A process-local cache, other than <see cref="IPersistentCacheProvider"/>, that holds data keyed by HLA nomenclature
/// version (see <see cref="HlaVersionedCacheKey"/>). The HLA Metadata Dictionary cache invalidation must clear it when
/// the dictionary is recreated.
/// </summary>
public interface IHlaVersionedCache
{
    /// <summary>
    /// Evicts every entry whose key satisfies <paramref name="keyPredicate"/>, in this process.
    /// </summary>
    void RemoveWhere(Func<string, bool> keyPredicate);
}
