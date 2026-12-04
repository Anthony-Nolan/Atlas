namespace Atlas.RepeatSearch.Data.Models;

public enum CanonicalResultSetStatus
{
    InProgress = 0,
    Complete = 1,

    /// <summary>
    /// The retention job is deleting the rows of the set, in batches. Repeat searches do not use the set, so none of them reads it while
    /// it is only partly deleted. A set is marked in the same statement that checks that it is still expired.
    /// When all rows are deleted, the job marks the set <see cref="Expired"/>.
    /// </summary>
    Deleting = 2,

    /// <summary>
    /// The retention job has deleted all donor codes of the set. The row stays, so that a repeat search of the original search fails at
    /// once as expired, and does not wait as for a set that is not stored yet. The set keeps its <see cref="CanonicalResultSet.LastUsedAt"/>.
    /// Stores, repeat searches and the retention job do not use the set again: the index that the job reads does not include it.
    /// </summary>
    Expired = 3
}
