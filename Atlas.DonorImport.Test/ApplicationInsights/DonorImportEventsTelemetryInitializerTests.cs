using Atlas.DonorImport.ApplicationInsights;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using NUnit.Framework;

namespace Atlas.DonorImport.Test.ApplicationInsights;

[TestFixture]
internal class DonorImportEventsTelemetryInitializerTests
{
    private Fixture fixture;
    private DonorImportEventsTelemetryInitializer initializer;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        initializer = new DonorImportEventsTelemetryInitializer();
    }

    [TestCase(DonorImportEvents.CompletedEventName)]
    [TestCase(DonorImportEvents.FailedEventName)]
    [TestCase(DonorImportEvents.StalledEventName)]
    public void Initialize_DonorImportEvent_SetsSamplingPercentageTo100(string eventName)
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
    public void Initialize_TraceWithCompletedEventName_LeavesSamplingPercentageUnset()
    {
        var telemetry = new TraceTelemetry(DonorImportEvents.CompletedEventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }
}
