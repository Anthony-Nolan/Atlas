using System;
using System.Collections.Generic;
using System.Linq;
using Atlas.MatchPrediction.ApplicationInsights;
using Atlas.MatchPrediction.Services.Precompute;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using NUnit.Framework;

namespace Atlas.MatchPrediction.Test.ApplicationInsights;

[TestFixture]
internal class PrecomputedGenotypeSetsUsedTelemetryInitializerTests
{
    private Fixture fixture;
    private PrecomputedGenotypeSetsUsedTelemetryInitializer initializer;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        initializer = new PrecomputedGenotypeSetsUsedTelemetryInitializer();
    }

    [Test]
    public void Initialize_UsageEvent_SetsSamplingPercentageTo100()
    {
        var telemetry = new EventTelemetry(DonorGenotypeSetBatchCompleter.UsageEventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().Be(100);
    }

    /// <summary>The random name gets a fixed test name, so that the name of the test case is the same each time NUnit finds the tests.</summary>
    private static IEnumerable<TestCaseData> OtherEventNames() =>
    [
        new TestCaseData(new Fixture().Create<string>()).SetName("{m}(RandomName)"),
        new TestCaseData(DonorGenotypeSetBatchCompleter.StoreFailedEventName).SetName("{m}(StoreFailedEvent)"),
    ];

    [TestCaseSource(nameof(OtherEventNames))]
    public void Initialize_OtherEvent_LeavesSamplingPercentageUnset(string eventName)
    {
        var telemetry = new EventTelemetry(eventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }

    [Test]
    public void Initialize_TraceWithUsageEventName_LeavesSamplingPercentageUnset()
    {
        var telemetry = new TraceTelemetry(DonorGenotypeSetBatchCompleter.UsageEventName);

        initializer.Initialize(telemetry);

        ((ISupportSampling)telemetry).SamplingPercentage.Should().BeNull();
    }

    /// <summary>
    /// The initializer works only because the samplers of the SDK skip an item whose sampling percentage is set already. This checks
    /// that with the version of the SDK that Atlas uses.
    /// </summary>
    [Test]
    public void TrackEvent_WithOnePercentSampling_SendsEveryUsageEvent()
    {
        const int eventCount = 100;
        var otherEventName = fixture.Create<string>();
        var sentEvents = new List<EventTelemetry>();

        using var configuration = new TelemetryConfiguration();
        configuration.ConnectionString = $"InstrumentationKey={fixture.Create<Guid>()}";
        configuration.TelemetryChannel = new CollectingChannel(sentEvents);
        configuration.TelemetryInitializers.Add(initializer);
        configuration.DefaultTelemetrySink.TelemetryProcessorChainBuilder.UseSampling(1).Build();
        var client = new TelemetryClient(configuration);

        for (var i = 0; i < eventCount; i++)
        {
            client.TrackEvent(DonorGenotypeSetBatchCompleter.UsageEventName);
            client.TrackEvent(otherEventName);
        }

        sentEvents.Count(e => e.Name == DonorGenotypeSetBatchCompleter.UsageEventName).Should().Be(eventCount);
        sentEvents.Count(e => e.Name == otherEventName).Should().BeLessThan(eventCount, "the other events are sampled");
    }

    private sealed class CollectingChannel(List<EventTelemetry> sentEvents) : ITelemetryChannel
    {
        public bool? DeveloperMode { get; set; }
        public string EndpointAddress { get; set; } = string.Empty;

        public void Send(ITelemetry item) => sentEvents.Add((EventTelemetry)item);

        public void Flush()
        {
        }

        public void Dispose()
        {
        }
    }
}
