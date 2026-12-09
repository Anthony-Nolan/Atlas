using Atlas.MatchingAlgorithm.Services.DataRefresh;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;

namespace Atlas.MatchingAlgorithm.ApplicationInsights;

/// <summary>
/// Keeps the events of the data refresh out of sampling: the stage events, the completed event, the events of a manual decision and the
/// stall recovery event. The worker's TelemetryClient samples events, and the <c>excludedTypes</c> of host.json apply only to the host
/// process. The samplers of the SDK do not sample an item whose sampling percentage is set already, and initializers run before them.
/// The alerts on the data refresh read these events.
/// </summary>
internal class DataRefreshEventsTelemetryInitializer : ITelemetryInitializer
{
    public void Initialize(ITelemetry telemetry)
    {
        if (telemetry is EventTelemetry
            {
                Name: DataRefreshEvents.StageStartedEventName
                or DataRefreshEvents.StageCompletedEventName
                or DataRefreshEvents.CompletedEventName
                or DataRefreshManualDecisionEvents.PausedEventName
                or DataRefreshManualDecisionEvents.PausedAgainEventName
                or DataRefreshManualDecisionEvents.DecisionTakenEventName
                or DataRefreshManualDecisionEvents.ResumedEventName
                or DataRefreshWatchdog.StallRecoveredEventName
            } eventTelemetry)
        {
            ((ISupportSampling)eventTelemetry).SamplingPercentage = 100;
        }
    }
}
