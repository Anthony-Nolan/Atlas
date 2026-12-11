using Atlas.Functions.ApplicationInsights;
using Atlas.Functions.Services.DataState;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using NUnit.Framework;

namespace Atlas.Functions.Test.ApplicationInsights;

[TestFixture]
internal class AtlasDataStateTelemetryInitializerTests
{
    private Fixture fixture = null!;
    private AtlasDataStateTelemetryInitializer initializer = null!;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        initializer = new AtlasDataStateTelemetryInitializer();
    }

    [Test]
    public void Initialize_AtlasDataStateEvent_SetsSamplingPercentageTo100()
    {
        var telemetry = new EventTelemetry(AtlasDataStateEvent.Name);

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
    public void Initialize_TraceWithAtlasDataStateEventName_LeavesSamplingPercentageUnset()
    {
        var telemetry = new TraceTelemetry(AtlasDataStateEvent.Name);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }
}
