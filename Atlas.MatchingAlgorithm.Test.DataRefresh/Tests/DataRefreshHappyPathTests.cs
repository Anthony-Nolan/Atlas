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
/// One full data refresh with the donor genotype precomputation, as the manual case "Atlas - Data Refresh - Happy path"
/// (Testiny TC-99) runs it on DEV, on a few donors: the refresh is requested over HTTP, runs every stage, and the
/// precompute worker computes every batch. Run with Redis and without it, as an app runs when the cache is down.
/// </summary>
[TestFixture]
[NonParallelizable]
[Category(TestSettings.InProcessCategory)]
internal class DataRefreshHappyPathTests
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

    [TestCase(true, TestName = "DataRefresh_WithPrecomputation_CompletesSuccessfully_WithRedis")]
    [TestCase(false, TestName = "DataRefresh_WithPrecomputation_CompletesSuccessfully_WithoutRedis")]
    public async Task DataRefresh_WithPrecomputation_CompletesSuccessfully(bool distributedCache)
    {
        environment = await DataRefreshTestEnvironment.Create(distributedCache);
        var dataRefresh = await environment.StartDataRefresh(environment.DataRefreshSettings());
        environment.StartPrecomputeWorker(environment.PrecomputeWorkerSettings());

        var response = await dataRefresh.Adapter.InvokeHttp(
            "SubmitDataRefreshRequestManual",
            JsonConvert.SerializeObject(new DataRefreshRequest { ForceDataRefresh = true }));

        response.StatusCode.Should().Be(200, response.Body);
        var submitted = JsonConvert.DeserializeObject<DataRefreshResponse>(response.Body);
        submitted.WasRefreshRun.Should().BeTrue();
        var recordId = submitted.DataRefreshRecordId!.Value;

        var completed = await environment.WaitForCompletion(dataRefresh, recordId);
        completed.WasSuccessful.Should().BeTrue();

        var record = await environment.ReadRecord(recordId);
        record.RefreshEndUtc.Should().NotBeNull();
        record.WasSuccessful.Should().BeTrue();
        record.RefreshAttemptedCount.Should().Be(1);
        record.HlaNomenclatureVersion.Should().Be(TestData.HlaNomenclatureVersion);
        new[]
        {
            record.MetadataDictionaryRefreshCompleted, record.IndexDeletionCompleted, record.DataDeletionCompleted,
            record.DatabaseScalingSetupCompleted, record.DonorImportCompleted, record.DonorHlaProcessingCompleted,
            record.IndexRecreationCompleted, record.DonorGenotypePrecomputationCompleted, record.DatabaseScalingTearDownCompleted,
            record.QueuedDonorUpdatesCompleted,
        }.Should().AllSatisfy(completed => completed.Should().NotBeNull()).And.BeInAscendingOrder();
        record.AwaitingManualDecisionSinceUtc.Should().BeNull();
        record.PendingManualDecision.Should().BeNull();

        var database = Enum.Parse<TransientDatabase>(record.Database);
        var precomputation = await environment.ReadTransient(database, async context => new
        {
            Donors = await context.Donors.CountAsync(),
            Run = await context.DonorGenotypePrecomputationRuns.SingleAsync(run => run.DataRefreshRecordId == recordId),
            BatchStatuses = await context.DonorGenotypePrecomputationBatches.Select(batch => batch.Status).ToListAsync(),
            DonorsWithGenotypeSets = await context.DonorSubjectGenotypeSets.Select(link => link.DonorId).Distinct().CountAsync(),
            UnrepresentedValues = await context.SubjectGenotypeSetValues.CountAsync(value => value.IsUnrepresented),
        });

        precomputation.Donors.Should().Be(environment.DonorCount);
        precomputation.Run.Status.Should().Be(DonorGenotypePrecomputationRunStatus.Completed);
        precomputation.Run.TotalDonorCount.Should().Be(environment.DonorCount);
        precomputation.BatchStatuses.Should().HaveCount(precomputation.Run.TotalBatchCount!.Value)
            .And.AllBeEquivalentTo(DonorGenotypePrecomputationBatchStatus.ResultsReceived);
        precomputation.DonorsWithGenotypeSets.Should().Be(environment.DonorCount);
        precomputation.UnrepresentedValues.Should().Be(0, "the frequency set holds the haplotypes of every donor");

        // Support gets these on the notifications topic, and nothing on the alerts topic: no stage and no batch failed.
        // The app sends them before the completion message.
        var notifications = await environment.ReceiveNotifications();
        notifications.Select(notification => notification.Summary).Should().Contain(
        [
            $"Data refresh requested (#{recordId})",
            $"Data refresh in progress (#{recordId}:1)",
            $"Data refresh successful (#{recordId})",
        ]);
        var alerts = await environment.ReceiveAlerts();
        alerts.Select(alert => $"{alert.Priority}: {alert.Summary}").Should().BeEmpty();

        // The import of the frequency set caches the active sets before the apps start, so only the keys beyond those show
        // that the apps used Redis.
        var redisKeys = await environment.CountRedisKeys();
        if (distributedCache)
        {
            redisKeys.Should().BeGreaterThan(environment.RedisKeysAfterSeed,
                "the apps share the frequency sets and the computed values through Redis");
        }
        else
        {
            environment.RedisKeysAfterSeed.Should().Be(0, "the import may not use Redis when the cache is turned off");
            redisKeys.Should().Be(0, "no app may use Redis when the cache is turned off");
        }
    }
}
