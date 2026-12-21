namespace Atlas.MatchingAlgorithm.Settings;

public class ScoringCacheSettings
{
    public const int DefaultMaximumEntries = 1_000_000;

    /// <summary>
    /// The most entries that the scoring cache of one process keeps: one entry for each (kind, HLA nomenclature version,
    /// locus, donor name, patient name). At the limit, new entries are not kept, and about 5 % of the entries are removed
    /// in the background. The effect is more calculations, not wrong results. Below 20, 5 % rounds down to no entries, so
    /// the cache removes nothing at the limit: it keeps its first entries until they expire.
    /// </summary>
    public int MaximumEntries { get; set; } = DefaultMaximumEntries;
}
