using System.Text.Json.Serialization;

namespace Atlas.SearchTracking.Common.Enums;

/// <summary>
/// The step of match prediction that failed.
/// The names are also used as the exception <c>Stage</c> in Application Insights and the <c>StageReached</c> that the search consumer
/// gets, so do not rename them.
/// Search Tracking stores the name in <c>nvarchar(50)</c> columns.
/// The Service Bus message has the number, so add new values at the end.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchPredictionFailureStage
{
    /// <summary>No longer sent, kept for older rows: the preparation of the batches on the sequential path, removed in ATL-664.</summary>
    PrepareMatchPredictionBatches,

    /// <summary>No longer sent, kept for older rows: the run of the batches on the sequential path.</summary>
    RunMatchPredictionAlgorithm,

    /// <summary>No longer sent, kept for older rows: the persistence of the search results on the sequential path.</summary>
    PersistSearchResults,

    /// <summary>
    /// The <c>MatchPredictionStarted</c> search tracking activity, which runs before the dispatch.
    /// </summary>
    Orchestrator,

    /// <summary>
    /// The preparation and dispatch of the match prediction batches. Also a failed publish of the batch messages inside
    /// the activity, which the finaliser reports, while the consumer gets <see cref="MatchPredictionBatchProcessing"/> as the stage reached.
    /// </summary>
    PrepareAndDispatchParallelMatchPredictionBatches,

    /// <summary>The processing of the batches by the worker, or an abandoned run.</summary>
    MatchPredictionBatchProcessing,

    /// <summary>The finalisation of the run.</summary>
    MatchPredictionCompletion,
}
