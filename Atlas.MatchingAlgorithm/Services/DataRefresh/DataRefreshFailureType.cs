using Atlas.MatchingAlgorithm.Data.Persistent.Models;

namespace Atlas.MatchingAlgorithm.Services.DataRefresh;

/// <summary>What closed a data refresh record as failed.</summary>
public enum DataRefreshFailureType
{
    /// <summary>The orchestrator closed the record as failed after an exception in the run.</summary>
    Error,

    /// <summary>Support sent the <see cref="DataRefreshManualDecision.Fail"/> decision for a paused record.</summary>
    ManualDecision,

    /// <summary>
    /// The cleanup closed the open record: the manual HTTP function, or the dead-letter trigger of the request subscription.
    /// </summary>
    Cleanup
}
