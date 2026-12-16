using Atlas.Client.Models.SupportMessages;
using Atlas.MatchingAlgorithm.Data.Context;
using Atlas.MatchingAlgorithm.Data.Models.Entities;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;
using Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Tests;

/// <summary>
/// Data refreshes in which batches of the precomputation fail, and the failed donors are not above the threshold. The
/// precompute worker starts broken: it cannot read the frequency sets, so the batches it takes fail. When batches have
/// failed for good, the worker is "fixed" - its host restarts without the fault, as a new revision would - and computes
/// the other batches. The refresh continues and succeeds, and support gets one medium-priority summary alert.
/// </summary>
[TestFixture]
[NonParallelizable]
[Category(TestSettings.InProcessCategory)]
internal class FailedPrecomputationBatchesTests
{
    private const string FailedBatchErrorPattern =
        @"^\d+ group\(s\) failed with an error of unknown cause, and a retry computes them again\. First, group \d+: " +
        @"The maximum number of retries \(5\) was exceeded while executing database operations with 'SqlServerRetryingExecutionStrategy'";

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

    /// <summary>
    /// The manual case "Failed Precomputation Batches Below Threshold" (Testiny TC-101), on a few donors: the worker has the
    /// connection string of a server that does not exist, each batch gets one retry, and the worker is fixed after the
    /// first batches have failed for good.
    /// </summary>
    [Test]
    [TestinyCase(101)]
    public async Task DataRefresh_WithUnreachableDatabaseOfWorker_RetriesBatches_ThenCompletesWithFailuresAndAlerts()
    {
        // Six batches: enough for some to be left to the fixed worker.
        const int groupsPerBatch = 2;
        const int maxBatchRetries = 1;
        const int maxFailedDonorFraction = 1;

        // Without Redis: a broken worker must not read the frequency sets from the cache.
        environment = await DataRefreshTestEnvironment.Create(distributedCache: false);

        var dataRefreshSettings = environment.DataRefreshSettings();
        dataRefreshSettings["DataRefresh:Precompute:GroupsPerBatch"] = groupsPerBatch.ToString();
        dataRefreshSettings["DataRefresh:Precompute:MaxBatchRetries"] = maxBatchRetries.ToString();
        dataRefreshSettings["DataRefresh:Precompute:MaxFailedDonorFraction"] = maxFailedDonorFraction.ToString();
        // Slower than the other tests: a batch is "Failed" only until the next requeue, and the test must see it.
        dataRefreshSettings["DataRefresh:Precompute:RequeueBatchesCronSchedule"] = "*/15 * * * * *";
        var dataRefresh = await environment.StartDataRefresh(dataRefreshSettings);

        var workerSettings = environment.PrecomputeWorkerSettings();
        var brokenWorkerSettings = new Dictionary<string, string>(workerSettings)
        {
            ["ConnectionStrings:MatchPredictionSql"] =
                "Server=tcp:invalid-server.invalid,1433;Database=invalid;User ID=invalid;Password=invalid;Connect Timeout=5;",
            // One batch at a time, so that only a few batches fail for good before the worker is fixed.
            ["PrecomputeWorker:MaxConcurrentCalls"] = "1",
        };
        var brokenWorker = environment.StartPrecomputeWorker(brokenWorkerSettings);

        var recordId = await DataRefreshTestEnvironment.RequestDataRefresh(dataRefresh);
        var database = Enum.Parse<TransientDatabase>((await environment.ReadRecord(recordId)).Database);

        // The first failures, before the retry
        var batches = await WaitForBatches(
            dataRefresh,
            database,
            batch => batch.Status == DonorGenotypePrecomputationBatchStatus.Failed && batch.RetryCount == 0,
            "a batch failed for the first time");
        batches.Should().NotContain(batch => batch.Status == DonorGenotypePrecomputationBatchStatus.ResultsReceived);

        var startedRecord = await environment.ReadRecord(recordId);
        startedRecord.RefreshAttemptedCount.Should().Be(1);
        startedRecord.RefreshEndUtc.Should().BeNull();
        var startedRun = await ReadRun(database, recordId);

        // The first batches with no retries left
        batches = await WaitForBatches(
            dataRefresh,
            database,
            batch => batch.Status == DonorGenotypePrecomputationBatchStatus.PermanentlyFailed,
            "a batch failed for good");
        batches.Should().NotContain(batch => batch.Status == DonorGenotypePrecomputationBatchStatus.ResultsReceived);

        await environment.Stop(brokenWorker);
        environment.StartPrecomputeWorker(workerSettings);

        var completed = await environment.WaitForCompletion(dataRefresh, recordId);
        completed.WasSuccessful.Should().BeTrue("the failed donors are not above the threshold");

        var record = await environment.ReadRecord(recordId);
        record.Database.Should().Be(startedRecord.Database);
        record.WasSuccessful.Should().BeTrue();
        record.DonorGenotypePrecomputationCompleted.Should().NotBeNull();
        record.DatabaseScalingTearDownCompleted.Should().NotBeNull();
        record.QueuedDonorUpdatesCompleted.Should().NotBeNull();
        record.RefreshEndUtc.Should().NotBeNull();
        record.AwaitingManualDecisionSinceUtc.Should().BeNull("the refresh pauses only above the threshold");
        record.PendingManualDecision.Should().BeNull();

        var run = await ReadRun(database, recordId);
        run.Id.Should().Be(startedRun.Id);
        run.Status.Should().Be(DonorGenotypePrecomputationRunStatus.CompletedWithFailures);
        run.TotalBatchCount.Should().Be(startedRun.TotalBatchCount);
        run.TotalDonorCount.Should().Be(startedRun.TotalDonorCount).And.Be(environment.DonorCount);

        batches = await environment.ReadTransient(database, ReadBatches);
        var failedBatches = batches.Where(batch => batch.Status == DonorGenotypePrecomputationBatchStatus.PermanentlyFailed).ToList();
        var computedBatches = batches.Where(batch => batch.Status == DonorGenotypePrecomputationBatchStatus.ResultsReceived).ToList();
        (failedBatches.Count + computedBatches.Count).Should().Be(run.TotalBatchCount);
        failedBatches.Should().AllSatisfy(batch =>
        {
            batch.RetryCount.Should().Be(maxBatchRetries);
            batch.FailureMessage.Should().MatchRegex(FailedBatchErrorPattern);
            batch.FailureException.Should().Contain("A network-related or instance-specific error occurred");
        });
        computedBatches.Should().Contain(batch => batch.RetryCount == maxBatchRetries, "the fixed worker computes the retries");

        // The typings of these donors are ambiguous for every combination of loci, so a donor with no failure has a set for each.
        var combinationCount = Enum.GetValues<AllowedLociKey>().Length;
        var storedRows = await environment.ReadTransient(database, async context => new
        {
            Values = await context.SubjectGenotypeSetValues.CountAsync(),
            Links = await context.DonorSubjectGenotypeSets.CountAsync(),
            FailedDonors = await context.Donors.CountAsync(donor =>
                context.DonorSubjectGenotypeSets.Count(link => link.DonorId == donor.DonorId) < combinationCount),
        });
        storedRows.Values.Should().BeGreaterThan(0);
        storedRows.Links.Should().BeGreaterThan(0);
        storedRows.FailedDonors.Should().BeGreaterThan(0);

        var notifications = await environment.ReceiveNotifications();
        notifications.Select(notification => notification.Summary).Should().Contain(
        [
            $"Data refresh requested (#{recordId})",
            $"Data refresh in progress (#{recordId}:1)",
            $"Data refresh successful (#{recordId})",
        ]);

        // One alert: none for each batch, and none about a pause
        var alert = (await environment.ReceiveAlerts()).Should().ContainSingle().Subject;
        alert.Priority.Should().Be(Priority.Medium);
        alert.Summary.Should().Be(
            $"Data refresh donor genotype precomputation failed for {storedRows.FailedDonors} donor(s) (#{recordId})");

        // The message of each batch has its group number, so each batch has its own line
        var failures = failedBatches.OrderBy(batch => batch.Id).Select(batch => $"- Batch {batch.Id}: {batch.FailureMessage}");
        var expectedDescription = $"""
            The donor genotype precomputation run {run.Id} (data refresh record {recordId}) has finished with failures.
            {storedRows.FailedDonors} of {run.TotalDonorCount} donors ({(double)storedRows.FailedDonors / run.TotalDonorCount:P3}) have no stored genotype set for at least one combination of loci. This is at or below the threshold of {maxFailedDonorFraction:P3}.
            Permanently failed batches: {failedBatches.Count}. Failed groups in the other batches: 0.
            The data refresh continued.

            The first failure of each distinct message:
            {string.Join('\n', failures)}
            """;
        alert.Description.ReplaceLineEndings().Should().Be(expectedDescription.ReplaceLineEndings());
    }

    /// <summary>
    /// A variant with an exact number of failed batches, no retries, and a threshold that all the batches failing would be
    /// above. The worker fails with a known temporary error (see <see cref="BrokenPrecomputeWorker"/>).
    /// </summary>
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

        var recordId = await DataRefreshTestEnvironment.RequestDataRefresh(dataRefresh);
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

    private Task<List<DonorGenotypePrecomputationBatch>> WaitForBatches(
        DataRefreshFunctionsHost dataRefresh,
        TransientDatabase database,
        Func<DonorGenotypePrecomputationBatch, bool> isExpected,
        string description) =>
        environment.WaitForTransient(
            dataRefresh, database, ReadBatches, batches => batches.Any(isExpected), environment.Timeouts.RefreshCompleted, description);

    private static Task<List<DonorGenotypePrecomputationBatch>> ReadBatches(SearchAlgorithmContext context) =>
        context.DonorGenotypePrecomputationBatches.ToListAsync();

    private Task<DonorGenotypePrecomputationRun> ReadRun(TransientDatabase database, int recordId) =>
        environment.ReadTransient(database, context =>
            context.DonorGenotypePrecomputationRuns.SingleAsync(run => run.DataRefreshRecordId == recordId));
}
