using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Atlas.DonorImport.Data.Models;
using Atlas.DonorImport.Services.DonorCounts;
using AwesomeAssertions;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using NUnit.Framework;

namespace Atlas.DonorImport.Test.Services.DonorCounts;

[TestFixture]
internal class SearchableDonorCountMetricsTests
{
    private CapturingChannel channel;
    private TelemetryConfiguration configuration;
    private TelemetryClient telemetryClient;
    private SearchableDonorCountMetrics metrics;

    [SetUp]
    public void SetUp()
    {
        channel = new CapturingChannel();
        configuration = new TelemetryConfiguration
        {
            TelemetryChannel = channel,
            ConnectionString = "InstrumentationKey=00000000-0000-0000-0000-000000000000"
        };
        telemetryClient = new TelemetryClient(configuration);
        metrics = new SearchableDonorCountMetrics(telemetryClient);
    }

    [TearDown]
    public void TearDown()
    {
        configuration.Dispose();
    }

    [Test]
    public void RecordSearchableDonorCount_SendsMetricWithRegistryCodeAndDonorTypeDimensions()
    {
        metrics.RecordSearchableDonorCount("REG1", DatabaseDonorType.Cord, 12345678901);
        telemetryClient.Flush();

        var metric = SentMetrics().Should().ContainSingle().Subject;
        metric.Name.Should().Be("SearchableDonorCount");
        metric.Sum.Should().Be(12345678901);
        metric.Count.Should().Be(1);
        metric.Properties.Should().Contain("RegistryCode", "REG1").And.Contain("DonorType", "Cord");
    }

    [Test]
    public void RecordSearchableDonorCount_WithMoreThanDefaultLimitOfRegistries_RecordsEveryRegistry()
    {
        const int registryCount = 300;

        var results = Enumerable.Range(0, registryCount)
            .SelectMany(i => new[]
            {
                metrics.RecordSearchableDonorCount($"REG{i}", DatabaseDonorType.Adult, i),
                metrics.RecordSearchableDonorCount($"REG{i}", DatabaseDonorType.Cord, i)
            })
            .ToList();
        telemetryClient.Flush();

        results.Should().AllSatisfy(r => r.Should().BeTrue());
        SentMetrics().Should().HaveCount(registryCount * 2);
    }

    [Test]
    public void RecordNotRecordedCount_SendsMetricWithNoDimensions()
    {
        metrics.RecordNotRecordedCount(3);
        telemetryClient.Flush();

        var metric = SentMetrics().Should().ContainSingle().Subject;
        metric.Name.Should().Be("SearchableDonorCount.NotRecorded");
        metric.Sum.Should().Be(3);
        metric.Properties.Keys.Should().NotContain(new[] { "RegistryCode", "DonorType" });
    }

    private IReadOnlyCollection<MetricTelemetry> SentMetrics() => channel.Items.OfType<MetricTelemetry>().ToList();

    private sealed class CapturingChannel : ITelemetryChannel
    {
        public ConcurrentQueue<ITelemetry> Items { get; } = new();
        public bool? DeveloperMode { get; set; }
        public string EndpointAddress { get; set; }
        public void Send(ITelemetry item) => Items.Enqueue(item);
        public void Flush() { }
        public void Dispose() { }
    }
}
