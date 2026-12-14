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
    /// <summary>Sequential path: the preparation of the match prediction batches.</summary>
    PrepareMatchPredictionBatches,

    /// <summary>Sequential path: the run of the match prediction batches.</summary>
    RunMatchPredictionAlgorithm,

    /// <summary>Sequential path: the persistence of the search results.</summary>
    PersistSearchResults,

    /// <summary>
    /// Sequential path: other orchestrator code, or a search tracking activity.
    /// Parallel path: the <c>MatchPredictionStarted</c> search tracking activity, which runs before the dispatch.
    /// </summary>
    Orchestrator,

    /// <summary>
    /// Parallel path: the preparation and dispatch of the match prediction batches. Also a failed publish of the batch messages inside
    /// the activity, which the finaliser reports, while the consumer gets <see cref="MatchPredictionBatchProcessing"/> as the stage reached.
    /// </summary>
    PrepareAndDispatchParallelMatchPredictionBatches,

    /// <summary>Parallel path: the processing of the batches by the worker, or an abandoned run.</summary>
    MatchPredictionBatchProcessing,

    /// <summary>Parallel path: the finalisation of the run.</summary>
    MatchPredictionCompletion,
}
