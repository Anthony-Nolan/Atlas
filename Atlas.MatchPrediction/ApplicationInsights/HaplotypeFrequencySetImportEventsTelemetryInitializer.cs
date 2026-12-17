using Atlas.MatchPrediction.Services.HaplotypeFrequencies;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;

namespace Atlas.MatchPrediction.ApplicationInsights;

/// <summary>
/// Keeps the "HF set import failed" and "Haplotype Frequency Set Import Succeeded" events out of sampling: the worker's TelemetryClient
/// samples events, and the <c>excludedTypes</c> of host.json apply only to the host process. The samplers of the SDK do not sample an item
/// whose sampling percentage is set already, and initializers run before them.
/// </summary>
internal class HaplotypeFrequencySetImportEventsTelemetryInitializer : ITelemetryInitializer
{
    public void Initialize(ITelemetry telemetry)
    {
        if (telemetry is EventTelemetry
            {
                Name: HaplotypeFrequencySetImportEvents.FailedEventName or HaplotypeFrequencyService.ImportSucceededEventName
            } eventTelemetry)
        {
            ((ISupportSampling)eventTelemetry).SamplingPercentage = 100;
        }
    }
}
