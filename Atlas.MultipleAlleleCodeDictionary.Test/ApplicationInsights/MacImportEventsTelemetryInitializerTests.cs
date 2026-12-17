using Atlas.MultipleAlleleCodeDictionary.ApplicationInsights;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using NUnit.Framework;

namespace Atlas.MultipleAlleleCodeDictionary.Test.ApplicationInsights;

[TestFixture]
internal class MacImportEventsTelemetryInitializerTests
{
    private Fixture fixture;
    private MacImportEventsTelemetryInitializer initializer;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        initializer = new MacImportEventsTelemetryInitializer();
    }

    [Test]
    public void Initialize_MacImportCompletedEvent_SetsSamplingPercentageTo100()
    {
        var telemetry = new EventTelemetry(MacImportEvents.CompletedEventName);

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
    public void Initialize_TraceWithCompletedEventName_LeavesSamplingPercentageUnset()
    {
        var telemetry = new TraceTelemetry(MacImportEvents.CompletedEventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }
}
