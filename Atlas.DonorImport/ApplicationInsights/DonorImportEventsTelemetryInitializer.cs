using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;

namespace Atlas.DonorImport.ApplicationInsights;

/// <summary>
/// Keeps the "Donor import file completed", "Donor import file failed" and "Donor import file stalled" events out of sampling: the worker's
/// TelemetryClient samples events, and the <c>excludedTypes</c> of host.json apply only to the host process. The samplers of the SDK do not
/// sample an item whose sampling percentage is set already, and initializers run before them.
/// </summary>
internal class DonorImportEventsTelemetryInitializer : ITelemetryInitializer
{
    public void Initialize(ITelemetry telemetry)
    {
        if (telemetry is EventTelemetry
            {
                Name: DonorImportEvents.CompletedEventName or DonorImportEvents.FailedEventName or DonorImportEvents.StalledEventName
            } eventTelemetry)
        {
            ((ISupportSampling)eventTelemetry).SamplingPercentage = 100;
        }
    }
}
