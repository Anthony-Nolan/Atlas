#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using Atlas.Common.ApplicationInsights;
using Atlas.MatchingAlgorithm.ApplicationInsights;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;

namespace Atlas.MatchingAlgorithm.Services.DataRefresh;

/// <summary>
/// The Application Insights events of the stages and of the completion of a data refresh. Query:
/// <c>customEvents | where name startswith "Data refresh"</c>. Sampling does not drop the events:
/// <see cref="DataRefreshEventsTelemetryInitializer"/> keeps them out of it.
/// </summary>
public interface IDataRefreshEvents
{
    /// <summary>
    /// Sent when this attempt starts to run a stage, from scratch or as a continuation. A skipped stage sends no event.
    /// </summary>
    void StageStarted(int recordId, DataRefreshStage stage, DataRefreshStageExecutionMode executionMode);

    /// <summary>
    /// Sent when the completion of a stage is written to the record. A stage that throws, stops or pauses sends no completed event.
    /// </summary>
    /// <param name="duration">The time of this attempt's run of the stage, from its started event.</param>
    void StageCompleted(int recordId, DataRefreshStage stage, DataRefreshStageExecutionMode executionMode, TimeSpan duration);

    /// <summary>
    /// Sent when a manual decision writes the completion of a stage to the record: <see cref="DataRefreshManualDecision.Complete"/>
    /// for the donor genotype precomputation stage. The event has no execution mode and no duration, because no attempt ran the
    /// stage to its end.
    /// </summary>
    void StageCompletedByManualDecision(int recordId, DataRefreshStage stage, DataRefreshManualDecision decision);

    /// <summary>Sent when the record is closed as successful.</summary>
    /// <param name="refreshEndUtc">The end time written to the record.</param>
    void RefreshSucceeded(DataRefreshRecord record, string hlaNomenclatureVersion, DateTime refreshEndUtc);

    /// <summary>Sent when the record is closed as failed.</summary>
    /// <param name="record">The record, with the HLA Nomenclature version if the refresh has read it.</param>
    /// <param name="refreshEndUtc">The end time written to the record.</param>
    /// <param name="exception">
    /// The exception that failed the refresh, for <see cref="DataRefreshFailureType.Error"/>. The event has only the names of its type
    /// and of the type of the innermost exception that it wraps.
    /// </param>
    void RefreshFailed(DataRefreshRecord record, DateTime refreshEndUtc, DataRefreshFailureType failureType, Exception? exception = null);
}

/// <inheritdoc />
/// <remarks>
/// The events have no patient information. A failed refresh has the names of the exception types, never a message or a stack
/// trace.
/// </remarks>
internal class DataRefreshEvents : IDataRefreshEvents
{
    internal const string StageStartedEventName = "Data refresh stage started";
    internal const string StageCompletedEventName = "Data refresh stage completed";
    internal const string CompletedEventName = "Data refresh completed";

    private readonly IAtlasLogger logger;

    public DataRefreshEvents(IAtlasLogger logger)
    {
        this.logger = logger;
    }

    /// <inheritdoc />
    public void StageStarted(int recordId, DataRefreshStage stage, DataRefreshStageExecutionMode executionMode)
    {
        logger.SendEvent(StageStartedEventName, LogLevel.Info, StageProperties(recordId, stage, executionMode));
    }

    /// <inheritdoc />
    public void StageCompleted(int recordId, DataRefreshStage stage, DataRefreshStageExecutionMode executionMode, TimeSpan duration)
    {
        logger.SendEvent(StageCompletedEventName, LogLevel.Info, StageProperties(recordId, stage, executionMode), DurationMetrics(duration));
    }

    /// <inheritdoc />
    public void StageCompletedByManualDecision(int recordId, DataRefreshStage stage, DataRefreshManualDecision decision)
    {
        logger.SendEvent(StageCompletedEventName, LogLevel.Info, new Dictionary<string, string>
        {
            { "DataRefreshRecordId", recordId.ToString(CultureInfo.InvariantCulture) },
            { "Stage", stage.ToString() },
            { "ManualDecision", decision.ToString() }
        });
    }

    /// <inheritdoc />
    public void RefreshSucceeded(DataRefreshRecord record, string hlaNomenclatureVersion, DateTime refreshEndUtc)
    {
        var properties = CompletedProperties(record, success: true, hlaNomenclatureVersion);
        logger.SendEvent(CompletedEventName, LogLevel.Info, properties, DurationMetrics(refreshEndUtc - record.RefreshRequestedUtc));
    }

    /// <inheritdoc />
    public void RefreshFailed(DataRefreshRecord record, DateTime refreshEndUtc, DataRefreshFailureType failureType, Exception? exception = null)
    {
        var properties = CompletedProperties(record, success: false, record.HlaNomenclatureVersion);
        properties.Add("FailureType", failureType.ToString());
        if (exception != null)
        {
            properties.Add("ExceptionType", exception.GetType().Name);

            // A wrapper, such as the exception of the donor import stage, does not show the cause. The innermost exception does.
            var innermostException = exception.GetBaseException();
            if (!ReferenceEquals(innermostException, exception))
            {
                properties.Add("InnerExceptionType", innermostException.GetType().Name);
            }
        }

        logger.SendEvent(CompletedEventName, LogLevel.Warn, properties, DurationMetrics(refreshEndUtc - record.RefreshRequestedUtc));
    }

    private static Dictionary<string, string> StageProperties(int recordId, DataRefreshStage stage, DataRefreshStageExecutionMode executionMode) =>
        new()
        {
            { "DataRefreshRecordId", recordId.ToString(CultureInfo.InvariantCulture) },
            { "Stage", stage.ToString() },
            { "ExecutionMode", executionMode.ToString() }
        };

    /// <param name="hlaNomenclatureVersion">Left out of the event when it is empty: the refresh has not read the version.</param>
    private static Dictionary<string, string> CompletedProperties(DataRefreshRecord record, bool success, string? hlaNomenclatureVersion)
    {
        var properties = new Dictionary<string, string>
        {
            { "DataRefreshRecordId", record.Id.ToString(CultureInfo.InvariantCulture) },
            { "Success", success ? "true" : "false" },
            { "TargetDatabase", TargetDatabase(record.Database) }
        };

        if (!string.IsNullOrEmpty(hlaNomenclatureVersion))
        {
            properties.Add("HlaNomenclatureVersion", hlaNomenclatureVersion);
        }

        return properties;
    }

    private static Dictionary<string, double> DurationMetrics(TimeSpan duration) => new()
    {
        { "DurationMs", duration.TotalMilliseconds }
    };

    /// <returns>"A" or "B" for a stored transient database, or any other stored value unchanged.</returns>
    private static string TargetDatabase(string database) => database switch
    {
        nameof(TransientDatabase.DatabaseA) => "A",
        nameof(TransientDatabase.DatabaseB) => "B",
        _ => database
    };
}
