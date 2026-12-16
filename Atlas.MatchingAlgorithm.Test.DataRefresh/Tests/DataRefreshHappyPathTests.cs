using Atlas.MatchingAlgorithm.Data.Context;
using Atlas.MatchingAlgorithm.Data.Models.Entities;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Functions.DataRefresh.Functions.Debug;
using Atlas.MatchingAlgorithm.Functions.DataRefresh.Models.Debug.Precompute;
using Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;
using Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Tests;

/// <summary>
/// One full data refresh with the donor genotype precomputation, as the manual case "Atlas - Data Refresh - Happy path"
/// (Testiny TC-99) runs it on DEV, on a few donors: the refresh is requested over HTTP, runs every stage, and the
/// precompute worker computes every batch. Run with Redis and without it, as an app runs when the cache is down.
/// <para>
/// Not covered from the case: the tables of the HLA Metadata Dictionary in storage (the dictionary is file-backed here),
/// the replicas of the worker's container app, the import of a donor from a file, and the last safely processed donor of the
/// record (the app writes it only from the third batch of 2000 donors).
/// </para>
/// </summary>
[TestFixture]
[NonParallelizable]
[Category(TestSettings.InProcessCategory)]
[TestinyCase(99, coverage: 90)]
internal class DataRefreshHappyPathTests
{
    /// <summary>With no earlier refresh, database A is the active one, so the refresh fills database B.</summary>
    private const TransientDatabase ActiveDatabase = TransientDatabase.DatabaseA;
    private const TransientDatabase DormantDatabase = TransientDatabase.DatabaseB;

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
        await environment.SeedExampleDonors();
        await SeedLeftovers(DormantDatabase);
        var activeTablesWithLeftovers = await SeedLeftovers(ActiveDatabase);
        var dataRefresh = await environment.StartDataRefresh(environment.DataRefreshSettings());

        var recordId = await DataRefreshTestEnvironment.RequestDataRefresh(dataRefresh);

        // The worker is not started yet, so the refresh cannot get past the precomputation while the test looks at its start.
        var startedRecord = await environment.WaitForRecord(
            dataRefresh,
            recordId,
            record => record.DataDeletionCompleted != null,
            environment.Timeouts.RefreshCompleted,
            "the data of the dormant database is deleted");
        AssertRefreshIsRunning(startedRecord, LeaseDuration(dataRefresh));
        startedRecord.Database.Should().Be(DormantDatabase.ToString());
        (await environment.ReadTransient(DormantDatabase, LeftoverData.TablesWithLeftovers)).Should().BeEmpty();

        environment.StartPrecomputeWorker(environment.PrecomputeWorkerSettings());

        var completed = await environment.WaitForCompletion(dataRefresh, recordId);
        completed.WasSuccessful.Should().BeTrue();

        // The app releases the lease after it has sent the completion message.
        var record = await environment.WaitForRecord(
            dataRefresh, recordId, record => record.LeaseOwner == null, environment.Timeouts.RefreshCompleted, "the lease is released");
        AssertRefreshIsCompleted(record, startedRecord);
        await AssertPrecomputationIsCompleted(recordId);

        foreach (var example in TestData.ExampleDonors)
        {
            await AssertDonorIsImported(example.Donor.ExternalDonorCode);
            await AssertGenotypeSetsAreStored(example);
        }

        await AssertDebugEndpointAgreesWithStoredSets(dataRefresh);
        await AssertHlaTablesHaveRows();
        (await environment.ReadTransient(ActiveDatabase, LeftoverData.TablesWithLeftovers)).Should().BeEquivalentTo(
            activeTablesWithLeftovers, "searches use the active database during the refresh, so the refresh may not touch it");

        await AssertSupportIsNotifiedOfSuccess(recordId);
        await AssertRedisIsUsedOnlyWhenOn(distributedCache);
    }

    /// <returns>The tables that got a row.</returns>
    private async Task<IReadOnlyList<string>> SeedLeftovers(TransientDatabase database)
    {
        var seededTables = await environment.ReadTransient(database, LeftoverData.Seed);
        var tablesWithLeftovers = await environment.ReadTransient(database, LeftoverData.TablesWithLeftovers);
        tablesWithLeftovers.Should().HaveCount(seededTables);
        return tablesWithLeftovers;
    }

    private static TimeSpan LeaseDuration(DataRefreshFunctionsHost dataRefresh) =>
        TimeSpan.FromMinutes(dataRefresh.Services.GetRequiredService<IConfiguration>().GetValue<int>("DataRefresh:LeaseDurationMinutes"));

    /// <summary>The refresh ended in its first attempt, every stage in its order, and the values of its start are kept.</summary>
    private static void AssertRefreshIsCompleted(DataRefreshRecord record, DataRefreshRecord startedRecord)
    {
        record.LeaseExpiresUtc.Should().BeNull();
        record.Database.Should().Be(startedRecord.Database);
        record.RefreshRequestedUtc.Should().Be(startedRecord.RefreshRequestedUtc);
        record.RefreshLastContinuedUtc.Should().Be(startedRecord.RefreshLastContinuedUtc);
        record.HlaMetadataDictionarySnapshotUtc.Should().Be(startedRecord.HlaMetadataDictionarySnapshotUtc);
        record.WasSuccessful.Should().BeTrue();
        record.RefreshAttemptedCount.Should().Be(1);
        record.HlaNomenclatureVersion.Should().Be(TestData.HlaNomenclatureVersion);
        record.SupportComments.Should().BeNull();
        new[]
        {
            record.MetadataDictionaryRefreshCompleted, record.IndexDeletionCompleted, record.DataDeletionCompleted,
            record.DatabaseScalingSetupCompleted, record.DonorImportCompleted, record.DonorHlaProcessingCompleted,
            record.IndexRecreationCompleted, record.DonorGenotypePrecomputationCompleted, record.DatabaseScalingTearDownCompleted,
            record.QueuedDonorUpdatesCompleted, record.RefreshEndUtc,
        }.Should().AllSatisfy(completed => completed.Should().NotBeNull()).And.BeInAscendingOrder();
        record.AwaitingManualDecisionSinceUtc.Should().BeNull();
        record.PendingManualDecision.Should().BeNull();
    }

    /// <summary>The worker computed every batch, and every donor with an ambiguous typing has genotype sets.</summary>
    private async Task AssertPrecomputationIsCompleted(int recordId)
    {
        var precomputation = await environment.ReadTransient(DormantDatabase, async context => new
        {
            Donors = await context.Donors.CountAsync(),
            Run = await context.DonorGenotypePrecomputationRuns.SingleAsync(run => run.DataRefreshRecordId == recordId),
            BatchStatuses = await context.DonorGenotypePrecomputationBatches.Select(batch => batch.Status).ToListAsync(),
            DonorsWithGenotypeSets = await context.DonorSubjectGenotypeSets.Select(link => link.DonorId).Distinct().CountAsync(),
        });

        precomputation.Donors.Should().Be(environment.DonorCount);
        precomputation.Run.Status.Should().Be(DonorGenotypePrecomputationRunStatus.Completed);
        precomputation.Run.TotalDonorCount.Should().Be(environment.DonorCount);
        precomputation.BatchStatuses.Should().HaveCount(precomputation.Run.TotalBatchCount!.Value)
            .And.AllBeEquivalentTo(DonorGenotypePrecomputationBatchStatus.ResultsReceived);
        precomputation.DonorsWithGenotypeSets.Should().Be(
            environment.DonorCount - TestData.ExampleDonors.Count(example => example.StoredCombinations.Count == 0));
    }

    /// <summary>
    /// Support gets these on the notifications topic, and nothing on the alerts topic: no stage and no batch failed. The app
    /// sends them before the completion message.
    /// </summary>
    private async Task AssertSupportIsNotifiedOfSuccess(int recordId)
    {
        var notifications = await environment.ReceiveNotifications();
        notifications.Select(notification => notification.Summary).Should().Contain(
        [
            $"Data refresh requested (#{recordId})",
            $"Data refresh in progress (#{recordId}:1)",
            $"Data refresh successful (#{recordId})",
        ]);
        var alerts = await environment.ReceiveAlerts();
        alerts.Select(alert => $"{alert.Priority}: {alert.Summary}").Should().BeEmpty();
    }

    /// <summary>
    /// The import of the frequency set caches the active sets before the apps start, so only the keys beyond those show that
    /// the apps used Redis.
    /// </summary>
    private async Task AssertRedisIsUsedOnlyWhenOn(bool distributedCache)
    {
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

    private static void AssertRefreshIsRunning(DataRefreshRecord record, TimeSpan leaseDuration)
    {
        record.RefreshAttemptedCount.Should().Be(1);
        record.RefreshRequestedUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(5));
        record.RefreshLastContinuedUtc.Should().BeAfter(record.RefreshRequestedUtc);
        record.HlaNomenclatureVersion.Should().Be(TestData.HlaNomenclatureVersion);
        record.HlaMetadataDictionarySnapshotUtc.Should().BeAfter(record.RefreshRequestedUtc);
        record.MetadataDictionaryRefreshCompleted.Should().BeOnOrAfter(record.HlaMetadataDictionarySnapshotUtc!.Value);
        record.LeaseOwner.Should().NotBeNull();
        record.LeaseExpiresUtc.Should().BeCloseTo(DateTime.UtcNow + leaseDuration, TimeSpan.FromMinutes(2));

        new[]
        {
            record.DonorGenotypePrecomputationCompleted, record.DatabaseScalingTearDownCompleted, record.QueuedDonorUpdatesCompleted,
            record.RefreshEndUtc, record.AwaitingManualDecisionSinceUtc,
        }.Should().AllSatisfy(time => time.Should().BeNull());
        record.WasSuccessful.Should().BeNull();
        record.PendingManualDecision.Should().BeNull();
        record.SupportComments.Should().BeNull();
    }

    /// <summary>The donor has its row, its log row and the HLA of the donor store in the matching tables.</summary>
    private async Task AssertDonorIsImported(string externalDonorCode)
    {
        var storeDonor = await environment.ReadStoreDonor(externalDonorCode);
        var imported = await environment.ReadTransient(DormantDatabase, async context =>
        {
            var donor = await context.Donors.SingleAsync(donor => donor.ExternalDonorCode == externalDonorCode);
            return new
            {
                Log = await context.DonorManagementLogs.SingleAsync(log => log.DonorId == donor.DonorId),
                A = await ReadHlaNames(context, context.MatchingHlaAtA, donor.DonorId),
                B = await ReadHlaNames(context, context.MatchingHlaAtB, donor.DonorId),
                C = await ReadHlaNames(context, context.MatchingHlaAtC, donor.DonorId),
                Dqb1 = await ReadHlaNames(context, context.MatchingHlaAtDqb1, donor.DonorId),
                Drb1 = await ReadHlaNames(context, context.MatchingHlaAtDrb1, donor.DonorId),
            };
        });

        imported.Log.SequenceNumberOfLastUpdate.Should().Be(-1, "the donor comes from the import, not from an update");
        imported.Log.LastUpdateDateTime.Should().Be(storeDonor.LastUpdated);
        imported.A.Should().Equal(storeDonor.A_1, storeDonor.A_2);
        imported.B.Should().Equal(storeDonor.B_1, storeDonor.B_2);
        imported.C.Should().Equal(storeDonor.C_1, storeDonor.C_2);
        imported.Dqb1.Should().Equal(storeDonor.DQB1_1, storeDonor.DQB1_2);
        imported.Drb1.Should().Equal(storeDonor.DRB1_1, storeDonor.DRB1_2);
    }

    private static Task<List<string>> ReadHlaNames(SearchAlgorithmContext context, IQueryable<MatchingHla> matchingHla, int donorId) =>
        matchingHla
            .Where(hla => hla.DonorId == donorId)
            .OrderBy(hla => hla.TypePosition)
            .Join(context.HlaNames, hla => hla.HlaNameId, name => name.Id, (_, name) => name.Name)
            .ToListAsync();

    private async Task AssertGenotypeSetsAreStored(ExampleDonor example)
    {
        var storedSets = await environment.ReadTransient(DormantDatabase, context => (
            from donor in context.Donors
            join link in context.DonorSubjectGenotypeSets on donor.DonorId equals link.DonorId
            join value in context.SubjectGenotypeSetValues on link.SubjectGenotypeSetValueId equals value.Id
            where donor.ExternalDonorCode == example.Donor.ExternalDonorCode
            select new { link.AllowedLociKey, value.IsUnrepresented }).ToListAsync());

        storedSets.Should().BeEquivalentTo(
            example.StoredCombinations.Select(combination => new { AllowedLociKey = combination, example.IsUnrepresented }),
            example.Donor.ExternalDonorCode);
    }

    /// <summary>The debug endpoint computes the sets again: those that it finds ambiguous are those that are stored.</summary>
    private static async Task AssertDebugEndpointAgreesWithStoredSets(DataRefreshFunctionsHost dataRefresh)
    {
        var request = new ComputeGenotypeSetsRequest
        {
            ExternalDonorCodes = TestData.ExampleDonors.Select(example => example.Donor.ExternalDonorCode).ToList(),
        };
        var response = await dataRefresh.Adapter.InvokeHttp(
            nameof(PrecomputeDebugFunctions.ComputeGenotypeSets), JsonConvert.SerializeObject(request));
        response.StatusCode.Should().Be(200, response.Body);

        var subjects = JsonConvert.DeserializeObject<ComputeGenotypeSetsResponse>(response.Body).Subjects;
        subjects.Should().HaveCount(TestData.ExampleDonors.Count);
        foreach (var example in TestData.ExampleDonors)
        {
            var sets = subjects.Single(subject => subject.ExternalDonorCode == example.Donor.ExternalDonorCode).GenotypeSets;
            sets.Select(set => set.AllowedLociKey).Should().BeEquivalentTo(Enum.GetValues<AllowedLociKey>());

            var ambiguousSets = sets.Where(set => set.IsUnambiguousAtSmallGGroup == false).ToList();
            ambiguousSets.Select(set => set.AllowedLociKey).Should().BeEquivalentTo(example.StoredCombinations, example.Donor.ExternalDonorCode);
            ambiguousSets.Should().AllSatisfy(set => set.IsUnrepresented.Should().Be(example.IsUnrepresented));
        }
    }

    private async Task AssertHlaTablesHaveRows()
    {
        var hasRows = await environment.ReadTransient(DormantDatabase, async context => new[]
        {
            await context.HlaNames.AnyAsync(),
            await context.PGroupNames.AnyAsync(),
            await context.HlaNamePGroupRelationsAtA.AnyAsync(),
            await context.HlaNamePGroupRelationAtB.AnyAsync(),
            await context.HlaNamePGroupRelationAtC.AnyAsync(),
            await context.HlaNamePGroupRelationAtDqb1.AnyAsync(),
            await context.HlaNamePGroupRelationAtDrb1.AnyAsync(),
        });
        hasRows.Should().AllBeEquivalentTo(true);
    }
}
