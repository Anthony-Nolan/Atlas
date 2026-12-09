using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using Atlas.MatchingAlgorithm.Test.Integration.TestHelpers.Repositories;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.DataRefresh;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Integration.IntegrationTests.DataRefresh;

/// <summary>
/// The orchestrator reads the open record with <see cref="IDataRefreshHistoryRepository.GetIncompleteRefreshJobs"/>, and the
/// runner reads it again with <see cref="IDataRefreshHistoryRepository.GetRecord"/>, in the same scope. Both must give the same
/// tracked instance: the orchestrator sends the "Data refresh completed" event of a failed refresh with the HLA nomenclature
/// version that the runner set on the record. Against a real database, because this is the identity resolution of EF Core.
/// </summary>
[TestFixture]
internal class DataRefreshOpenRecordTrackingTests
{
    private Fixture fixture;
    private ITestDataRefreshHistoryRepository dataRefreshHistoryRepository;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        dataRefreshHistoryRepository = DependencyInjection.DependencyInjection.Provider.GetService<ITestDataRefreshHistoryRepository>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await dataRefreshHistoryRepository.RemoveAllDataRefreshRecords();
        IntegrationTestSetUp.RunInitialDataRefresh();
    }

    [Test]
    public async Task GetRecord_InTheScopeThatReadTheOpenRecord_ReturnsTheSameInstance()
    {
        var recordId = await dataRefreshHistoryRepository.Create(DataRefreshRecordBuilder.New.Build());
        using var scope = DependencyInjection.DependencyInjection.BackingProvider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IDataRefreshHistoryRepository>();
        var openRecord = repository.GetIncompleteRefreshJobs().Single(r => r.Id == recordId);

        var record = await repository.GetRecord(recordId);

        record.Should().BeSameAs(openRecord);
    }

    [Test]
    public async Task UpdateExecutionDetails_InTheScopeThatReadTheOpenRecord_SetsTheVersionOnThatRecord()
    {
        var recordId = await dataRefreshHistoryRepository.Create(DataRefreshRecordBuilder.New.Build());
        var hlaNomenclatureVersion = fixture.Create<string>();
        using var scope = DependencyInjection.DependencyInjection.BackingProvider.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IDataRefreshHistoryRepository>();
        var openRecord = repository.GetIncompleteRefreshJobs().Single(r => r.Id == recordId);

        await repository.UpdateExecutionDetails(recordId, hlaNomenclatureVersion);

        openRecord.HlaNomenclatureVersion.Should().Be(hlaNomenclatureVersion);
    }
}
