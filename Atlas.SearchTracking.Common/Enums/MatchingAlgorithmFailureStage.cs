using System.Text.Json.Serialization;

namespace Atlas.SearchTracking.Common.Enums;

/// <summary>
/// The step of the matching algorithm that failed. Each step includes the search tracking events that are sent during it.
/// The names go to Application Insights, so do not rename them.
/// Search Tracking stores the name in <c>nvarchar(50)</c> columns.
/// The Service Bus message has the number, so add new values at the end.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchingAlgorithmFailureStage
{
    /// <summary>Sending the <c>MatchingAlgorithmAttemptStarted</c> event.</summary>
    Initiation,

    /// <summary>
    /// The validation of the search request. In a repeat search, it also marks the canonical result set of the original search as used.
    /// </summary>
    Validation,

    /// <summary>Matching and scoring, with the HLA lookups.</summary>
    AlgorithmCore,

    /// <summary>
    /// Repeat search only: the diff with the canonical result set, and the check that no other delivery recorded the repeat search.
    /// </summary>
    ResultsDiff,

    /// <summary>The upload of the results.</summary>
    PersistingResults,

    /// <summary>Publishing the matching results notification.</summary>
    ResultsNotification,

    /// <summary>Repeat search only: the change of the canonical result set after the notification.</summary>
    ApplyingResultsDiff,
}
