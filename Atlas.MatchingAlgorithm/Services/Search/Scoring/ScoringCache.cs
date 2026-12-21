using System;
using Atlas.Client.Models.Common.Results;
using Atlas.Client.Models.Search.Results.Matching.PerLocus;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders;
using LazyCache;
using Microsoft.Extensions.Caching.Memory;

namespace Atlas.MatchingAlgorithm.Services.Search.Scoring
{
    /// <summary>
    /// Wraps the scoring cache of <see cref="IScoringCacheProvider"/>: a LazyCache cache with an entry limit.
    /// Used to ensure consistent key creation for cached items
    /// </summary>
    public interface IScoringCache
    {
        MatchGrade GetOrAddMatchGrade(Locus locus, string patientHlaName, string donorHlaName, Func<ICacheEntry, MatchGrade> func);
        MatchConfidence GetOrAddMatchConfidence(Locus? locus, string patientHlaName, string donorHlaName, Func<ICacheEntry, MatchConfidence> func);
        bool? GetOrAddIsAntigenMatch(Locus? locus, string patientHlaName, string donorHlaName, Func<ICacheEntry, bool?> func);
    }

    public class ScoringCache : IScoringCache
    {
        /// <summary>
        /// The size must be on the policy, not set on the <see cref="ICacheEntry"/> in the factory: LazyCache commits the
        /// entry before the factory runs, and a cache with a size limit throws for an entry that has no size.
        /// </summary>
        private static readonly MemoryCacheEntryOptions EntryOptions = new()
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1)
        };

        private readonly IAppCache cache;
        private readonly IActiveHlaNomenclatureVersionAccessor hlaNomenclatureVersionAccessor;

        public ScoringCache(
            IScoringCacheProvider cacheProvider,
            IActiveHlaNomenclatureVersionAccessor hlaNomenclatureVersionAccessor)
        {
            cache = cacheProvider.Cache;
            this.hlaNomenclatureVersionAccessor = hlaNomenclatureVersionAccessor;
        }

        public MatchGrade GetOrAddMatchGrade(Locus locus, string patientHlaName, string donorHlaName, Func<ICacheEntry, MatchGrade> func)
        {
            var cacheKey = $"MatchGrade:v{hlaNomenclatureVersionAccessor.GetActiveHlaNomenclatureVersion()};l{locus};d{donorHlaName};p{patientHlaName}";
            return cache.GetOrAdd(cacheKey, e => Calculate(ScoringStage.GradeCalculation, ScoringStageTimings.CountGradeCalculation, func, e), EntryOptions);
        }

        public MatchConfidence GetOrAddMatchConfidence(
            Locus? locus,
            string patientHlaName,
            string donorHlaName,
            Func<ICacheEntry, MatchConfidence> func)
        {
            var cacheKey = $"MatchConfidence:v{hlaNomenclatureVersionAccessor.GetActiveHlaNomenclatureVersion()};l{locus};d{donorHlaName};p{patientHlaName}";
            return cache.GetOrAdd(cacheKey, e => Calculate(ScoringStage.ConfidenceCalculation, ScoringStageTimings.CountConfidenceCalculation, func, e), EntryOptions);
        }

        /// <inheritdoc />
        public bool? GetOrAddIsAntigenMatch(
            Locus? locus, 
            string patientHlaName, 
            string donorHlaName, 
            Func<ICacheEntry, bool?> func)
        {
            var cacheKey = $"IsAntigenMatch:v{hlaNomenclatureVersionAccessor.GetActiveHlaNomenclatureVersion()};l{locus};d{donorHlaName};p{patientHlaName}";
            return cache.GetOrAdd(cacheKey, e => Calculate(ScoringStage.AntigenMatchCalculation, ScoringStageTimings.CountAntigenMatchCalculation, func, e), EntryOptions);
        }

        /// <summary>Runs a cache miss's calculation, counted and timed for the ATL-446 scoring telemetry.</summary>
        private static T Calculate<T>(ScoringStage stage, Action count, Func<ICacheEntry, T> func, ICacheEntry entry)
        {
            count();
            using (ScoringStageTimings.Time(stage))
            {
                return func(entry);
            }
        }
    }
}