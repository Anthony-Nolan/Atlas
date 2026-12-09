using Atlas.DonorImport.Data.Models;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.Metrics;

namespace Atlas.DonorImport.Services.DonorCounts;

/// <summary>
/// The number of searchable donors of each registry, as an Application Insights metric.
/// </summary>
/// <remarks>
/// A pre-aggregated metric, split by the dimensions <c>RegistryCode</c> and <c>DonorType</c>. Query:
/// <c>customMetrics | where name == "SearchableDonorCount"</c>, with <c>customDimensions.RegistryCode</c> and
/// <c>customDimensions.DonorType</c>. Each run of the timer tracks one value for each registry and donor type, so use
/// the <c>max</c> of a time bin, not the sum.
/// <c>SearchableDonorCount.NotRecorded</c>, with no dimensions, is the number of registry and donor type pairs whose
/// count each run could not send.
/// </remarks>
internal interface ISearchableDonorCountMetrics
{
    /// <returns>False if the metric could not take the value, because it has reached its limit of series.</returns>
    bool RecordSearchableDonorCount(string registryCode, DatabaseDonorType donorType, long count);

    void RecordNotRecordedCount(int pairCount);
}

internal sealed class SearchableDonorCountMetrics : ISearchableDonorCountMetrics
{
    internal const string MetricName = "SearchableDonorCount";
    internal const string NotRecordedMetricName = "SearchableDonorCount.NotRecorded";

    // A metric id must always be used with the same dimensions.
    internal const string RegistryCodeDimension = "RegistryCode";
    internal const string DonorTypeDimension = "DonorType";

    // The default limit of 100 values for each dimension is too low: WMDA has more than 100 registries.
    // A value over a limit is dropped, so the limits are well above the number of registries.
    internal const int RegistryCodeValuesLimit = 2000;
    internal const int DonorTypeValuesLimit = 10;
    private const int SeriesCountLimit = RegistryCodeValuesLimit * 2;

    private static readonly MetricConfiguration Configuration = new(
        SeriesCountLimit,
        new[] { RegistryCodeValuesLimit, DonorTypeValuesLimit },
        new MetricSeriesConfigurationForMeasurement(restrictToUInt32Values: false));

    private readonly TelemetryClient telemetryClient;

    public SearchableDonorCountMetrics(TelemetryClient telemetryClient)
    {
        this.telemetryClient = telemetryClient;
    }

    public bool RecordSearchableDonorCount(string registryCode, DatabaseDonorType donorType, long count)
    {
        var metric = telemetryClient.GetMetric(
            new MetricIdentifier(MetricIdentifier.DefaultMetricNamespace, MetricName, RegistryCodeDimension, DonorTypeDimension),
            Configuration);

        return metric.TrackValue(count, registryCode, donorType.ToString());
    }

    public void RecordNotRecordedCount(int pairCount)
    {
        telemetryClient.GetMetric(NotRecordedMetricName).TrackValue(pairCount);
    }
}
