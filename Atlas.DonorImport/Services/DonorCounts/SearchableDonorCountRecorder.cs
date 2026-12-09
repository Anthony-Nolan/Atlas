using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.DonorImport.Data.Models;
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
    /// A registry and donor type that had donors on an earlier run, and have none now, get a count of 0.
    /// Sends no donor details: only registry codes, donor types and counts.
    /// </remarks>
    Task RecordSearchableDonorCounts();
}

internal class SearchableDonorCountRecorder : ISearchableDonorCountRecorder
{
    // The import file schema allows a null donPool, and the import does not check it, so a donor can have no registry code.
    // A metric dimension cannot be null, so such donors are counted under this value.
    internal const string MissingRegistryCode = "(none)";

    internal const string RecordedEventName = "Searchable donor counts recorded";
    internal const string PartlyRecordedEventName = "Searchable donor counts partly recorded";

    private readonly IDonorReadRepository donorReadRepository;
    private readonly ISearchableDonorCountRepository searchableDonorCountRepository;
    private readonly ISearchableDonorCountMetrics metrics;
    private readonly IAtlasLogger logger;
    private readonly TimeProvider timeProvider;

    public SearchableDonorCountRecorder(
        IDonorReadRepository donorReadRepository,
        ISearchableDonorCountRepository searchableDonorCountRepository,
        ISearchableDonorCountMetrics metrics,
        IAtlasLogger logger,
        TimeProvider timeProvider)
    {
        this.donorReadRepository = donorReadRepository;
        this.searchableDonorCountRepository = searchableDonorCountRepository;
        this.metrics = metrics;
        this.logger = logger;
        this.timeProvider = timeProvider;
    }

    public async Task RecordSearchableDonorCounts()
    {
        var stopwatch = Stopwatch.StartNew();
        var donorCounts = await donorReadRepository.GetDonorCountsByRegistryAndType();
        var queryMilliseconds = stopwatch.ElapsedMilliseconds;

        // Only after a successful count: a failed or missed run must not look like a registry that lost all its donors.
        var currentCounts = CurrentCounts(donorCounts);
        var lastRecordedCounts = await searchableDonorCountRepository.GetLastRecordedCounts();
        var zeroCounts = lastRecordedCounts
            .Where(c => !currentCounts.ContainsKey((c.RegistryCode, c.DonorType)))
            .Select(c => (c.RegistryCode, c.DonorType, Count: 0L))
            .ToList();
        var countsToRecord = currentCounts
            .Select(c => (c.Key.RegistryCode, c.Key.DonorType, Count: c.Value))
            .Concat(zeroCounts)
            .ToList();

        var notRecorded = new List<string>();
        long recordedDonors = 0;
        foreach (var (registryCode, donorType, count) in countsToRecord)
        {
            if (metrics.RecordSearchableDonorCount(registryCode, donorType, count))
            {
                recordedDonors += count;
            }
            else
            {
                notRecorded.Add($"{registryCode}/{donorType}");
            }
        }

        // A metric, not only the event, so that it is never sampled away.
        metrics.RecordNotRecordedCount(notRecorded.Count);

        var recordedAt = timeProvider.GetUtcNow();
        await searchableDonorCountRepository.ReplaceRecordedCounts(countsToRecord
            .Select(c => new SearchableDonorCount
            {
                RegistryCode = c.RegistryCode, DonorType = c.DonorType, DonorCount = c.Count, RecordedAt = recordedAt
            })
            .ToList());

        LogResult(countsToRecord.Count - notRecorded.Count, zeroCounts.Count, recordedDonors, notRecorded, queryMilliseconds);
    }

    // Two rows can have the same key after a missing registry code is replaced.
    private static Dictionary<(string RegistryCode, DatabaseDonorType DonorType), long> CurrentCounts(
        IEnumerable<RegistryDonorCount> donorCounts) =>
        donorCounts
            .GroupBy(c => (string.IsNullOrWhiteSpace(c.RegistryCode) ? MissingRegistryCode : c.RegistryCode, c.DonorType))
            .ToDictionary(g => g.Key, g => g.Sum(c => c.DonorCount));

    private void LogResult(
        int recordedPairs,
        int zeroCountPairs,
        long recordedDonors,
        IReadOnlyCollection<string> notRecorded,
        long queryMilliseconds)
    {
        var props = new Dictionary<string, string>
        {
            { "RecordedPairs", recordedPairs.ToString() },
            { "ZeroCountPairs", zeroCountPairs.ToString() },
            { "NotRecordedPairs", notRecorded.Count.ToString() },
            { "RecordedDonors", recordedDonors.ToString() },
            { "QueryMilliseconds", queryMilliseconds.ToString() }
        };

        if (notRecorded.Count == 0)
        {
            logger.SendEvent(RecordedEventName, LogLevel.Info, props);
            return;
        }

        // The metric has reached its limit of series: these counts were not sent.
        props["NotRecorded"] = string.Join(",", notRecorded);
        logger.SendEvent(PartlyRecordedEventName, LogLevel.Warn, props);
    }
}
