using Atlas.Client.Models.SupportMessages;
using Atlas.MatchingAlgorithm.Client.Models.DataRefresh;
using Atlas.MatchingAlgorithm.Data.Models.Entities;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Tests;

/// <summary>
/// The manual case "Failed Precomputation Batches Below Threshold" (Testiny TC-101), on a few donors. The precompute worker
/// starts broken: it cannot read the frequency sets, so the batches it takes fail, and with no retries they fail for good
/// (see <see cref="BrokenPrecomputeWorker"/>). When a known number of batches has failed for good, the worker is
/// "fixed" - its host restarts without the fault, as a new revision would - and computes the other batches. The failed
/// donors are below the threshold, so the refresh continues and succeeds, and support gets one medium-priority summary
/// alert.
/// </summary>
[TestFixture]
[NonParallelizable]
[Category(TestSettings.InProcessCategory)]
internal class FailedPrecomputationBatchesTests
{
    private DataRefreshTestEnvironment environment;

    [SetUp]
    public void SkipWithoutContainers()
    {
        if (!TestSettings.ShouldRun)
        {
            Assert.Ignore($"Set {TestSettings.RunVariable} and start the containers. See README.md of this project.");
        }
    }

    [TearDown]
    public async Task TearDown()
    {
        if (environment != null)
        {
            await environment.DisposeAsync();
        }
    }

    [Test]
    public async Task DataRefresh_WithFailedBatchesBelowThreshold_CompletesWithFailuresAndAlerts()
    {
        var scenario = TestSettings.Tests.FailedBatches;
        // Without Redis: a broken worker must not leave anything in the cache that the fixed worker would read.
        environment = await DataRefreshTestEnvironment.Create(distributedCache: false);

        var dataRefreshSettings = environment.DataRefreshSettings();
        dataRefreshSettings["DataRefresh:Precompute:GroupsPerBatch"] = scenario.GroupsPerBatch.ToString();
        dataRefreshSettings["DataRefresh:Precompute:MaxBatchRetries"] = "0";
        dataRefreshSettings["DataRefresh:Precompute:MaxFailedDonorFraction"] =
            scenario.MaxFailedDonorFraction.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var dataRefresh = await environment.StartDataRefresh(dataRefreshSettings);

        var workerSettings = environment.PrecomputeWorkerSettings();
        // One batch at a time: the broken worker counts a failed batch only when the batch ends, so with batches in
        // parallel it could fail more than FailedBatchCount of them.
        var brokenWorkerSettings = new Dictionary<string, string>(workerSettings) { ["PrecomputeWorker:MaxConcurrentCalls"] = "1" };
        var brokenWorker = environment.StartPrecomputeWorker(brokenWorkerSettings, BrokenPrecomputeWorker.Services(scenario.FailedBatchCount));

        var response = await dataRefresh.Adapter.InvokeHttp(
            "SubmitDataRefreshRequestManual",
            JsonConvert.SerializeObject(new DataRefreshRequest { ForceDataRefresh = true }));
        response.StatusCode.Should().Be(200, response.Body);
        var recordId = JsonConvert.DeserializeObject<DataRefreshResponse>(response.Body).DataRefreshRecordId!.Value;
        var database = Enum.Parse<TransientDatabase>((await environment.ReadRecord(recordId)).Database);

        await environment.WaitForTransient(
            dataRefresh,
            database,
            context => context.DonorGenotypePrecomputationBatches
                .CountAsync(batch => batch.Status == DonorGenotypePrecomputationBatchStatus.PermanentlyFailed),
            permanentlyFailed => permanentlyFailed >= scenario.FailedBatchCount,
            environment.Timeouts.RefreshCompleted,
            $"{scenario.FailedBatchCount} batches failed for good");

        await environment.Stop(brokenWorker);
        environment.StartPrecomputeWorker(workerSettings);

        var completed = await environment.WaitForCompletion(dataRefresh, recordId);
        completed.WasSuccessful.Should().BeTrue("the failed donors are below the threshold");

        var record = await environment.ReadRecord(recordId);
        record.WasSuccessful.Should().BeTrue();
        record.DonorGenotypePrecomputationCompleted.Should().NotBeNull();
        record.QueuedDonorUpdatesCompleted.Should().NotBeNull();
        record.AwaitingManualDecisionSinceUtc.Should().BeNull("the refresh pauses only above the threshold");
        record.PendingManualDecision.Should().BeNull();

        var precomputation = await environment.ReadTransient(database, async context => new
        {
            Run = await context.DonorGenotypePrecomputationRuns.SingleAsync(run => run.DataRefreshRecordId == recordId),
            BatchStatuses = await context.DonorGenotypePrecomputationBatches.Select(batch => batch.Status).ToListAsync(),
            DonorsWithGenotypeSets = await context.DonorSubjectGenotypeSets.Select(link => link.DonorId).Distinct().CountAsync(),
        });

        precomputation.Run.Status.Should().Be(DonorGenotypePrecomputationRunStatus.CompletedWithFailures);
        precomputation.Run.TotalBatchCount.Should().BeGreaterThan(scenario.FailedBatchCount,
            "the fixed worker must have batches left to compute: lower GroupsPerBatch if not");
        precomputation.BatchStatuses.Should().HaveCount(precomputation.Run.TotalBatchCount!.Value);
        precomputation.BatchStatuses.Count(status => status == DonorGenotypePrecomputationBatchStatus.PermanentlyFailed)
            .Should().Be(scenario.FailedBatchCount, "the broken worker fails only that many batches");
        precomputation.BatchStatuses.Where(status => status != DonorGenotypePrecomputationBatchStatus.PermanentlyFailed)
            .Should().AllBeEquivalentTo(DonorGenotypePrecomputationBatchStatus.ResultsReceived,
                "the fixed worker computes every batch that had not failed for good");
        precomputation.DonorsWithGenotypeSets.Should().BeGreaterThan(0);

        var alerts = await environment.ReceiveAlerts();
        alerts.Should().ContainSingle(alert => alert.Summary.StartsWith("Data refresh donor genotype precomputation failed for")
                                               && alert.Summary.EndsWith($"(#{recordId})"))
            .Which.Priority.Should().Be(Priority.Medium);
        alerts.Should().NotContain(alert => alert.Priority == Priority.High,
            $"the refresh neither paused nor failed. Alerts: {JsonConvert.SerializeObject(alerts)}");

        var notifications = await environment.ReceiveNotifications();
        notifications.Select(notification => notification.Summary).Should().Contain($"Data refresh successful (#{recordId})");
    }
}
