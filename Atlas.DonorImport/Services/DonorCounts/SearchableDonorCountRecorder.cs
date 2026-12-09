using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.DonorImport.Data.Repositories;

namespace Atlas.DonorImport.Services.DonorCounts;

public interface ISearchableDonorCountRecorder
{
    /// <summary>
    /// Counts the searchable donors of each registry and donor type in the donor store, and records the counts as the
    /// metric <c>SearchableDonorCount</c>.
    /// </summary>
    /// <remarks>
    /// Every donor in the donor store is searchable: a deleted donor is removed from the store.
    /// Sends no donor details: only registry codes, donor types and counts.
    /// </remarks>
    Task RecordSearchableDonorCounts();
}

internal class SearchableDonorCountRecorder : ISearchableDonorCountRecorder
{
    // A registry code is a required field of the import file, so a donor should never have none.
    // A metric dimension cannot be null, so such donors are counted under this value.
    internal const string MissingRegistryCode = "(none)";

    private readonly IDonorReadRepository donorReadRepository;
    private readonly ISearchableDonorCountMetrics metrics;
    private readonly IAtlasLogger logger;

    public SearchableDonorCountRecorder(
        IDonorReadRepository donorReadRepository,
        ISearchableDonorCountMetrics metrics,
        IAtlasLogger logger)
    {
        this.donorReadRepository = donorReadRepository;
        this.metrics = metrics;
        this.logger = logger;
    }

    public async Task RecordSearchableDonorCounts()
    {
        var stopwatch = Stopwatch.StartNew();
        var counts = await donorReadRepository.GetDonorCountsByRegistryAndType();
        var queryMilliseconds = stopwatch.ElapsedMilliseconds;

        // Two rows can have the same key after a missing registry code is replaced.
        var countsByKey = counts
            .GroupBy(c => (RegistryCode: string.IsNullOrWhiteSpace(c.RegistryCode) ? MissingRegistryCode : c.RegistryCode, c.DonorType))
            .Select(g => (g.Key.RegistryCode, g.Key.DonorType, Count: g.Sum(c => c.DonorCount)))
            .ToList();

        var notRecorded = new List<string>();
        foreach (var (registryCode, donorType, count) in countsByKey)
        {
            if (!metrics.RecordSearchableDonorCount(registryCode, donorType, count))
            {
                notRecorded.Add($"{registryCode}/{donorType}");
            }
        }

        if (notRecorded.Any())
        {
            logger.SendTrace(
                $"Could not record the searchable donor count of {notRecorded.Count} registry and donor type pair(s): the metric has reached its limit of series.",
                LogLevel.Warn,
                new Dictionary<string, string> { { "NotRecorded", string.Join(",", notRecorded) } });
        }

        logger.SendTrace(
            "Recorded the searchable donor counts",
            LogLevel.Info,
            new Dictionary<string, string>
            {
                { "Registries", countsByKey.Select(c => c.RegistryCode).Distinct().Count().ToString() },
                { "TotalDonors", countsByKey.Sum(c => c.Count).ToString() },
                { "QueryMilliseconds", queryMilliseconds.ToString() }
            });
    }
}
