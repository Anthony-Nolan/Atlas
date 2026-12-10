using System.Collections.Generic;
using Atlas.MatchingAlgorithm.ApplicationInsights;
using Atlas.MatchingAlgorithm.Services.DataRefresh;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.ApplicationInsights;

[TestFixture]
internal class DataRefreshEventsTelemetryInitializerTests
{
    private Fixture fixture;
    private DataRefreshEventsTelemetryInitializer initializer;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        initializer = new DataRefreshEventsTelemetryInitializer();
    }

    private static IEnumerable<string> DataRefreshEventNames() =>
    [
        DataRefreshEvents.StageStartedEventName,
        DataRefreshEvents.StageCompletedEventName,
        DataRefreshEvents.CompletedEventName,
        DataRefreshManualDecisionEvents.PausedEventName,
        DataRefreshManualDecisionEvents.PausedAgainEventName,
        DataRefreshManualDecisionEvents.DecisionTakenEventName,
        DataRefreshManualDecisionEvents.ResumedEventName,
        DataRefreshWatchdog.StallRecoveredEventName
    ];

    [TestCaseSource(nameof(DataRefreshEventNames))]
    public void Initialize_ForDataRefreshEvent_SetsSamplingPercentageTo100(string eventName)
    {
        var telemetry = new EventTelemetry(eventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().Be(100);
    }

    [Test]
    public void Initialize_ForOtherEvent_DoesNotSetSamplingPercentage()
    {
        var telemetry = new EventTelemetry(fixture.Create<string>());

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }

    [Test]
    public void Initialize_ForTrace_DoesNotSetSamplingPercentage()
    {
        var telemetry = new TraceTelemetry(DataRefreshEvents.CompletedEventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }
}
