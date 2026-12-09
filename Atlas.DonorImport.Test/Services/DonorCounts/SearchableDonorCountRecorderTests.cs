using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.DonorImport.Data.Models;
using Atlas.DonorImport.Data.Repositories;
using Atlas.DonorImport.Services.DonorCounts;
using AwesomeAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;

namespace Atlas.DonorImport.Test.Services.DonorCounts;

[TestFixture]
internal class SearchableDonorCountRecorderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private IDonorReadRepository donorReadRepository;
    private ISearchableDonorCountRepository countRepository;
    private ISearchableDonorCountMetrics metrics;
    private IAtlasLogger logger;
    private SearchableDonorCountRecorder recorder;
    private List<SearchableDonorCount> storedCounts;

    [SetUp]
    public void SetUp()
    {
        donorReadRepository = Substitute.For<IDonorReadRepository>();
        countRepository = Substitute.For<ISearchableDonorCountRepository>();
        metrics = Substitute.For<ISearchableDonorCountMetrics>();
        metrics.RecordSearchableDonorCount(default, default, default).ReturnsForAnyArgs(true);
        logger = Substitute.For<IAtlasLogger>();
        var timeProvider = Substitute.For<TimeProvider>();
        timeProvider.GetUtcNow().Returns(Now);

        // Acts like the table: the next run reads what the last run stored.
        storedCounts = new List<SearchableDonorCount>();
        countRepository.GetLastRecordedCounts().Returns(_ => storedCounts.ToList());
        countRepository.ReplaceRecordedCounts(Arg.Do<IReadOnlyCollection<SearchableDonorCount>>(c => storedCounts = c.ToList()));

        recorder = new SearchableDonorCountRecorder(donorReadRepository, countRepository, metrics, logger, timeProvider);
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
    public async Task RecordSearchableDonorCounts_StoresTheRecordedCounts()
    {
        GivenCounts(Count("REG1", DatabaseDonorType.Adult, 1000));

        await recorder.RecordSearchableDonorCounts();

        storedCounts.Should().BeEquivalentTo(new[]
        {
            new SearchableDonorCount { RegistryCode = "REG1", DonorType = DatabaseDonorType.Adult, DonorCount = 1000, RecordedAt = Now }
        });
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WhenRegistryHadDonorsOnLastRunAndHasNoneNow_RecordsZero()
    {
        GivenCounts(
            Count("REG1", DatabaseDonorType.Adult, 1000),
            Count("REG1", DatabaseDonorType.Cord, 20),
            Count("REG2", DatabaseDonorType.Adult, 5));
        await recorder.RecordSearchableDonorCounts();
        metrics.ClearReceivedCalls();

        GivenCounts(Count("REG1", DatabaseDonorType.Adult, 1000));
        await recorder.RecordSearchableDonorCounts();

        metrics.Received(1).RecordSearchableDonorCount("REG1", DatabaseDonorType.Adult, 1000);
        metrics.Received(1).RecordSearchableDonorCount("REG1", DatabaseDonorType.Cord, 0);
        metrics.Received(1).RecordSearchableDonorCount("REG2", DatabaseDonorType.Adult, 0);
        metrics.ReceivedWithAnyArgs(3).RecordSearchableDonorCount(default, default, default);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WhenRegistryStillHasNoDonors_KeepsRecordingZero()
    {
        GivenCounts(Count("REG1", DatabaseDonorType.Adult, 1000));
        await recorder.RecordSearchableDonorCounts();
        GivenCounts();
        await recorder.RecordSearchableDonorCounts();
        metrics.ClearReceivedCalls();

        await recorder.RecordSearchableDonorCounts();

        metrics.Received(1).RecordSearchableDonorCount("REG1", DatabaseDonorType.Adult, 0);
        storedCounts.Should().ContainSingle().Which.DonorCount.Should().Be(0);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WhenCountQueryFails_RecordsNothingAndKeepsStoredCounts()
    {
        GivenCounts(Count("REG1", DatabaseDonorType.Adult, 1000));
        await recorder.RecordSearchableDonorCounts();
        metrics.ClearReceivedCalls();
        countRepository.ClearReceivedCalls();
        donorReadRepository.GetDonorCountsByRegistryAndType().ThrowsAsync(new Exception("SQL timeout"));

        await recorder.Invoking(r => r.RecordSearchableDonorCounts()).Should().ThrowAsync<Exception>();

        metrics.DidNotReceiveWithAnyArgs().RecordSearchableDonorCount(default, default, default);
        await countRepository.DidNotReceiveWithAnyArgs().ReplaceRecordedCounts(default);
        storedCounts.Should().ContainSingle().Which.DonorCount.Should().Be(1000);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WithNoDonorsAndNoStoredCounts_RecordsNoCount()
    {
        GivenCounts();

        await recorder.RecordSearchableDonorCounts();

        metrics.DidNotReceiveWithAnyArgs().RecordSearchableDonorCount(default, default, default);
        metrics.Received(1).RecordNotRecordedCount(0);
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
    public async Task RecordSearchableDonorCounts_WhenAllCountsRecorded_SendsRecordedEventWithTotalsAndNoDonorDetails()
    {
        GivenCounts(Count("REG1", DatabaseDonorType.Adult, 1000), Count("REG2", DatabaseDonorType.Adult, 5));
        await recorder.RecordSearchableDonorCounts();
        logger.ClearReceivedCalls();
        metrics.ClearReceivedCalls();
        GivenCounts(Count("REG1", DatabaseDonorType.Adult, 1000), Count("REG1", DatabaseDonorType.Cord, 20));

        await recorder.RecordSearchableDonorCounts();

        logger.Received(1).SendEvent(
            SearchableDonorCountRecorder.RecordedEventName,
            LogLevel.Info,
            Arg.Is<Dictionary<string, string>>(p =>
                p["RecordedPairs"] == "3" &&
                p["ZeroCountPairs"] == "1" &&
                p["NotRecordedPairs"] == "0" &&
                p["RecordedDonors"] == "1020" &&
                p.ContainsKey("QueryMilliseconds") &&
                p.Count == 5));
        metrics.Received(1).RecordNotRecordedCount(0);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WhenMetricRejectsValue_SendsPartlyRecordedWarningWithOnlyRecordedDonors()
    {
        GivenCounts(
            Count("REG1", DatabaseDonorType.Adult, 1000),
            Count("REG2", DatabaseDonorType.Adult, 5));
        metrics.RecordSearchableDonorCount("REG1", DatabaseDonorType.Adult, 1000).Returns(false);

        await recorder.RecordSearchableDonorCounts();

        metrics.Received(1).RecordSearchableDonorCount("REG2", DatabaseDonorType.Adult, 5);
        metrics.Received(1).RecordNotRecordedCount(1);
        logger.Received(1).SendEvent(
            SearchableDonorCountRecorder.PartlyRecordedEventName,
            LogLevel.Warn,
            Arg.Is<Dictionary<string, string>>(p =>
                p["RecordedPairs"] == "1" &&
                p["NotRecordedPairs"] == "1" &&
                p["RecordedDonors"] == "5" &&
                p["NotRecorded"] == "REG1/Adult"));
        logger.DidNotReceive().SendEvent(
            SearchableDonorCountRecorder.RecordedEventName, Arg.Any<LogLevel>(), Arg.Any<Dictionary<string, string>>());
    }

    private void GivenCounts(params RegistryDonorCount[] counts)
    {
        donorReadRepository.GetDonorCountsByRegistryAndType().Returns(counts);
    }

    private static RegistryDonorCount Count(string registryCode, DatabaseDonorType donorType, long count) =>
        new() { RegistryCode = registryCode, DonorType = donorType, DonorCount = count };
}
