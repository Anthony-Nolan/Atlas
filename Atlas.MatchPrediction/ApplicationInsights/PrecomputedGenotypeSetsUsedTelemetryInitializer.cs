using Atlas.MatchPrediction.Services.Precompute;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;

namespace Atlas.MatchPrediction.ApplicationInsights;

/// <summary>
/// Keeps the "Precomputed genotype sets used" event out of sampling. The event is the only record of whether a batch used the stored
/// genotype sets, and a small search has only one batch, so sampling can drop the only record of a search. Two apps send the event: the
/// match prediction worker and Atlas.Functions. In both, the TelemetryClient samples events by default, and the <c>excludedTypes</c> of
/// host.json apply only to the Functions host process, not to this code. The samplers of the SDK do not sample an item whose sampling
/// percentage is set already, and initializers run before them.
/// </summary>
internal class PrecomputedGenotypeSetsUsedTelemetryInitializer : ITelemetryInitializer
{
    public void Initialize(ITelemetry telemetry)
    {
        if (telemetry is EventTelemetry { Name: DonorGenotypeSetBatchCompleter.UsageEventName } eventTelemetry)
        {
            ((ISupportSampling)eventTelemetry).SamplingPercentage = 100;
        }
    }
}
