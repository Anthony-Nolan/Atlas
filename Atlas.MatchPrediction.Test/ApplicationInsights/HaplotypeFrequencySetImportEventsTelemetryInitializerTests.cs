using Atlas.MatchPrediction.ApplicationInsights;
using Atlas.MatchPrediction.Services.HaplotypeFrequencies;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using NUnit.Framework;

namespace Atlas.MatchPrediction.Test.ApplicationInsights;

[TestFixture]
internal class HaplotypeFrequencySetImportEventsTelemetryInitializerTests
{
    private Fixture fixture;
    private HaplotypeFrequencySetImportEventsTelemetryInitializer initializer;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        initializer = new HaplotypeFrequencySetImportEventsTelemetryInitializer();
    }

    [TestCase(HaplotypeFrequencySetImportEvents.FailedEventName)]
    [TestCase(HaplotypeFrequencyService.ImportSucceededEventName)]
    public void Initialize_HaplotypeFrequencySetImportEvent_SetsSamplingPercentageTo100(string eventName)
    {
        var telemetry = new EventTelemetry(eventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().Be(100);
    }

    [Test]
    public void Initialize_OtherEvent_LeavesSamplingPercentageUnset()
    {
        var telemetry = new EventTelemetry(fixture.Create<string>());

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }

    [Test]
    public void Initialize_TraceWithFailedEventName_LeavesSamplingPercentageUnset()
    {
        var telemetry = new TraceTelemetry(HaplotypeFrequencySetImportEvents.FailedEventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }
}
