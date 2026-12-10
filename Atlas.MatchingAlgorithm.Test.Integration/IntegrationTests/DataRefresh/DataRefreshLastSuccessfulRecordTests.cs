using System;
using System.Threading.Tasks;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Test.Integration.TestHelpers.Repositories;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.DataRefresh;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Integration.IntegrationTests.DataRefresh;

/// <summary>
/// Covers the read of the last successful refresh record with all its columns, which gives the Atlas data state event the
/// active database, its HLA nomenclature version and the end time of its refresh. Against a real database, because the filter
/// and the order are in the SQL that the query emits.
/// </summary>
[TestFixture]
internal class DataRefreshLastSuccessfulRecordTests
{
    private Fixture fixture;
    private ITestDataRefreshHistoryRepository dataRefreshHistoryRepository;

    [SetUp]
    public async Task SetUp()
    {
        fixture = new Fixture();
        dataRefreshHistoryRepository = DependencyInjection.DependencyInjection.Provider.GetService<ITestDataRefreshHistoryRepository>();
        await dataRefreshHistoryRepository.RemoveAllDataRefreshRecords();
    }

    [TearDown]
    public async Task TearDown()
    {
        await dataRefreshHistoryRepository.RemoveAllDataRefreshRecords();
        IntegrationTestSetUp.RunInitialDataRefresh();
    }

    [Test]
    public async Task GetLastSuccessfulRecordAsync_ReturnsTheSuccessfulRecordWithTheLatestEndTime()
    {
        var now = DateTime.UtcNow;
        await ARecord(TransientDatabase.DatabaseA, wasSuccessful: true, refreshEndUtc: now.AddHours(-3));
        var latestSuccessful = await ARecord(TransientDatabase.DatabaseB, wasSuccessful: true, refreshEndUtc: now.AddHours(-2));
        await ARecord(TransientDatabase.DatabaseA, wasSuccessful: false, refreshEndUtc: now.AddHours(-1));
        await ARecord(TransientDatabase.DatabaseA, wasSuccessful: null, refreshEndUtc: null);

        var record = await dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync();

        record.Id.Should().Be(latestSuccessful.Id);
        record.Database.Should().Be(latestSuccessful.Database);
        record.HlaNomenclatureVersion.Should().Be(latestSuccessful.HlaNomenclatureVersion);
        record.RefreshEndUtc.Should().Be(latestSuccessful.RefreshEndUtc);
    }

    [Test]
    public async Task GetLastSuccessfulRecordAsync_WithNoSuccessfulRecord_ReturnsNull()
    {
        await ARecord(TransientDatabase.DatabaseA, wasSuccessful: false, refreshEndUtc: DateTime.UtcNow.AddHours(-1));
        await ARecord(TransientDatabase.DatabaseB, wasSuccessful: null, refreshEndUtc: null);

        var record = await dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync();

        record.Should().BeNull();
    }

    /// <param name="refreshEndUtc">Null for an open record.</param>
    private async Task<DataRefreshRecord> ARecord(TransientDatabase database, bool? wasSuccessful, DateTime? refreshEndUtc)
    {
        var record = DataRefreshRecordBuilder.New
            .WithDatabase(database)
            .Build();
        record.HlaNomenclatureVersion = fixture.Create<string>();
        record.WasSuccessful = wasSuccessful;
        record.RefreshEndUtc = refreshEndUtc;

        await dataRefreshHistoryRepository.Create(record);
        return record;
    }
}
