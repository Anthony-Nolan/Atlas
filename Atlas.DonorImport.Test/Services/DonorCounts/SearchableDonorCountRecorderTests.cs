using System.Collections.Generic;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.DonorImport.Data.Models;
using Atlas.DonorImport.Data.Repositories;
using Atlas.DonorImport.Services.DonorCounts;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.DonorImport.Test.Services.DonorCounts;

[TestFixture]
internal class SearchableDonorCountRecorderTests
{
    private IDonorReadRepository repository;
    private ISearchableDonorCountMetrics metrics;
    private IAtlasLogger logger;
    private SearchableDonorCountRecorder recorder;

    [SetUp]
    public void SetUp()
    {
        repository = Substitute.For<IDonorReadRepository>();
        metrics = Substitute.For<ISearchableDonorCountMetrics>();
        metrics.RecordSearchableDonorCount(default, default, default).ReturnsForAnyArgs(true);
        logger = Substitute.For<IAtlasLogger>();

        recorder = new SearchableDonorCountRecorder(repository, metrics, logger);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_RecordsTheCountOfEachRegistryAndDonorType()
    {
        GivenCounts(
            Count("REG1", DatabaseDonorType.Adult, 1000),
            Count("REG1", DatabaseDonorType.Cord, 20),
            Count("REG2", DatabaseDonorType.Adult, 5));

        await recorder.RecordSearchableDonorCounts();

        metrics.Received(1).RecordSearchableDonorCount("REG1", DatabaseDonorType.Adult, 1000);
        metrics.Received(1).RecordSearchableDonorCount("REG1", DatabaseDonorType.Cord, 20);
        metrics.Received(1).RecordSearchableDonorCount("REG2", DatabaseDonorType.Adult, 5);
        metrics.ReceivedWithAnyArgs(3).RecordSearchableDonorCount(default, default, default);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WithNoDonors_RecordsNoCount()
    {
        GivenCounts();

        await recorder.RecordSearchableDonorCounts();

        metrics.DidNotReceiveWithAnyArgs().RecordSearchableDonorCount(default, default, default);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public async Task RecordSearchableDonorCounts_WithMissingRegistryCode_RecordsCountUnderPlaceholder(string registryCode)
    {
        GivenCounts(Count(registryCode, DatabaseDonorType.Adult, 3));

        await recorder.RecordSearchableDonorCounts();

        metrics.Received(1).RecordSearchableDonorCount(SearchableDonorCountRecorder.MissingRegistryCode, DatabaseDonorType.Adult, 3);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WithNullAndEmptyRegistryCodes_RecordsTheirSumOnce()
    {
        GivenCounts(
            Count(null, DatabaseDonorType.Adult, 3),
            Count("", DatabaseDonorType.Adult, 4));

        await recorder.RecordSearchableDonorCounts();

        metrics.Received(1).RecordSearchableDonorCount(SearchableDonorCountRecorder.MissingRegistryCode, DatabaseDonorType.Adult, 7);
        metrics.ReceivedWithAnyArgs(1).RecordSearchableDonorCount(default, default, default);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_LogsTotalsWithNoDonorDetails()
    {
        GivenCounts(
            Count("REG1", DatabaseDonorType.Adult, 1000),
            Count("REG1", DatabaseDonorType.Cord, 20),
            Count("REG2", DatabaseDonorType.Adult, 5));

        await recorder.RecordSearchableDonorCounts();

        logger.Received(1).SendTrace(
            "Recorded the searchable donor counts",
            LogLevel.Info,
            Arg.Is<Dictionary<string, string>>(p =>
                p["Registries"] == "2" &&
                p["TotalDonors"] == "1025" &&
                p.ContainsKey("QueryMilliseconds") &&
                p.Count == 3));
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WhenMetricRejectsValue_LogsWarningAndRecordsTheRest()
    {
        GivenCounts(
            Count("REG1", DatabaseDonorType.Adult, 1000),
            Count("REG2", DatabaseDonorType.Adult, 5));
        metrics.RecordSearchableDonorCount("REG1", DatabaseDonorType.Adult, 1000).Returns(false);

        await recorder.RecordSearchableDonorCounts();

        metrics.Received(1).RecordSearchableDonorCount("REG2", DatabaseDonorType.Adult, 5);
        logger.Received(1).SendTrace(
            Arg.Any<string>(),
            LogLevel.Warn,
            Arg.Is<Dictionary<string, string>>(p => p["NotRecorded"] == "REG1/Adult"));
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WhenAllValuesRecorded_LogsNoWarning()
    {
        GivenCounts(Count("REG1", DatabaseDonorType.Adult, 1000));

        await recorder.RecordSearchableDonorCounts();

        logger.DidNotReceive().SendTrace(Arg.Any<string>(), LogLevel.Warn, Arg.Any<Dictionary<string, string>>());
    }

    private void GivenCounts(params RegistryDonorCount[] counts)
    {
        repository.GetDonorCountsByRegistryAndType().Returns(counts);
    }

    private static RegistryDonorCount Count(string registryCode, DatabaseDonorType donorType, long count) =>
        new() { RegistryCode = registryCode, DonorType = donorType, DonorCount = count };
}
