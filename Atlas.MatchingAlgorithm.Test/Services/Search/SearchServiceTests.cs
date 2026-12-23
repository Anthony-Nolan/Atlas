using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo.TransferModels;
using Atlas.MatchingAlgorithm.ApplicationInsights.ContextAwareLogging;
using Atlas.MatchingAlgorithm.Client.Models.Donors;
using Atlas.MatchingAlgorithm.Data.Models.SearchResults;
using Atlas.MatchingAlgorithm.Models;
using Atlas.MatchingAlgorithm.Services.Search;
using Atlas.MatchingAlgorithm.Services.Search.Matching;
using Atlas.MatchingAlgorithm.Services.Search.Scoring;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.SearchRequests;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.SearchResults;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.Search;

[TestFixture]
public class SearchServiceTests
{
    private Fixture fixture;
    private IMatchCriteriaMapper matchCriteriaMapper;
    private IMatchingService matchingService;
    private IMatchingAlgorithmSearchLogger searchLogger;
    private ISearchTrackingEventPublisher searchTrackingEventPublisher;
    private ISearchService searchService;

    private List<MatchResult> scoredRows;
    private bool rankInReverseOrder;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        scoredRows = new List<MatchResult>();
        rankInReverseOrder = false;

        matchCriteriaMapper = Substitute.For<IMatchCriteriaMapper>();
        GivenDonorMismatchCount(1);

        matchingService = Substitute.For<IMatchingService>();
        searchLogger = Substitute.For<IMatchingAlgorithmSearchLogger>();
        searchTrackingEventPublisher = Substitute.For<ISearchTrackingEventPublisher>();

        var scoringService = Substitute.For<IMatchScoringService>();
        scoringService.StreamScoring(default).ReturnsForAnyArgs(call => ScoreLikeTheRealService(call.Arg<StreamingMatchResultsScoringRequest>()));

        searchService = new SearchService(
            matchCriteriaMapper,
            scoringService,
            matchingService,
            searchLogger,
            searchTrackingEventPublisher);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Search_DonorFoundByTwoSubSearches_ScoresDonorOnceAndReturnsItOnce(bool isRepeatSearch)
    {
        var donorId = fixture.Create<int>();
        DateTimeOffset? cutOffDate = isRepeatSearch ? fixture.Create<DateTimeOffset>() : null;
        var firstRow = BuildRow(donorId);
        var secondRow = BuildRow(donorId);
        GivenSubSearchRows(new[] { firstRow }, new[] { secondRow });

        var results = (await searchService.Search(new SearchRequestBuilder().Build(), cutOffDate)).ToList();

        scoredRows.Should().ContainSingle().Which.Should().BeSameAs(firstRow);
        results.Should().ContainSingle().Which.AtlasDonorId.Should().Be(donorId);
        matchingService.Received().GetMatches(Arg.Any<MatchCriteria>(), cutOffDate);
    }

    [Test]
    public async Task Search_DonorFoundByTwoSubSearches_ReturnsTheFirstRow()
    {
        var donorId = fixture.Create<int>();
        var firstRow = BuildRow(donorId);
        var secondRow = BuildRow(donorId);
        secondRow.DonorInfo.DonorType = firstRow.DonorInfo.DonorType.Other();
        GivenSubSearchRows(new[] { firstRow }, new[] { secondRow });

        var results = (await searchService.Search(new SearchRequestBuilder().Build(), null)).ToList();

        results.Should().ContainSingle().Which.MatchingDonorInfo.DonorType.Should().Be(firstRow.DonorInfo.DonorType.ToAtlasClientModel());
    }

    [Test]
    public async Task Search_DonorHlaChangedAfterFirstSubSearch_ScoresEachTypingOnce()
    {
        // Two mismatches, one at each required locus, split the search into three sub-searches.
        GivenDonorMismatchCount(2);
        var donorId = fixture.Create<int>();
        var newHlaAtLocusA = fixture.Create<string>();
        var firstRow = BuildRow(donorId);
        var rowWithNewHla = BuildRow(donorId, newHlaAtLocusA);
        GivenSubSearchRows(new[] { firstRow }, new[] { rowWithNewHla }, new[] { BuildRow(donorId, newHlaAtLocusA) });

        var results = (await searchService.Search(new SearchRequestBuilder().Build(), null)).ToList();

        scoredRows.Should().Equal(firstRow, rowWithNewHla);
        results.Should().ContainSingle().Which.AtlasDonorId.Should().Be(donorId);
    }

    [Test]
    public async Task Search_DonorFoundAgainWithOtherHla_ScoresBothRows()
    {
        var donorId = fixture.Create<int>();
        GivenSubSearchRows(new[] { BuildRow(donorId) }, new[] { BuildRow(donorId, fixture.Create<string>()) });

        var results = (await searchService.Search(new SearchRequestBuilder().Build(), null)).ToList();

        scoredRows.Should().HaveCount(2).And.OnlyContain(row => row.DonorId == donorId);
        results.Should().ContainSingle().Which.AtlasDonorId.Should().Be(donorId);
    }

    [Test]
    public async Task Search_DonorFoundAgainWithOtherHla_ReturnsRowThatRankingPutsFirst()
    {
        var donorId = fixture.Create<int>();
        var laterRow = BuildRow(donorId, fixture.Create<string>());
        GivenSubSearchRows(new[] { BuildRow(donorId) }, new[] { laterRow });
        rankInReverseOrder = true;

        var results = (await searchService.Search(new SearchRequestBuilder().Build(), null)).ToList();

        results.Should().ContainSingle()
            .Which.MatchingResult.DonorHla.Should().BeEquivalentTo(laterRow.DonorInfo.HlaNames.ToPhenotypeInfoTransfer());
    }

    [Test]
    public async Task Search_DifferentDonorsInSubSearches_ReturnsEachDonorInStreamOrder()
    {
        var donorIds = fixture.CreateMany<int>(3).ToList();
        var (x, y, z) = (donorIds[0], donorIds[1], donorIds[2]);
        GivenSubSearchRows(new[] { BuildRow(x), BuildRow(y) }, new[] { BuildRow(y), BuildRow(z) });

        var results = (await searchService.Search(new SearchRequestBuilder().Build(), null)).ToList();

        results.Select(r => r.AtlasDonorId).Should().BeEquivalentTo(new[] { x, y, z }, options => options.WithStrictOrdering());
    }

    [Test]
    public async Task Search_SearchSplit_LogsDuplicateRowCountOnce()
    {
        var donorId = fixture.Create<int>();
        GivenSubSearchRows(new[] { BuildRow(donorId) }, new[] { BuildRow(donorId) });

        await searchService.Search(new SearchRequestBuilder().Build(), null);

        searchLogger.Received(1).SendTrace(
            Arg.Is<string>(message => message.StartsWith("Removed 1 duplicate rows")),
            Arg.Any<LogLevel>(),
            Arg.Any<Dictionary<string, string>>());
    }

    [Test]
    public async Task Search_SearchSplit_RunsEachSubSearchOnce()
    {
        GivenSubSearchRows(new[] { BuildRow(fixture.Create<int>()) }, new[] { BuildRow(fixture.Create<int>()) });

        await searchService.Search(new SearchRequestBuilder().Build(), null);

        matchingService.ReceivedWithAnyArgs(2).GetMatches(default, default);
    }

    [Test]
    public async Task Search_SearchSplit_SendsMatchingStartedAndEndedOnce()
    {
        GivenSubSearchRows(new[] { BuildRow(fixture.Create<int>()) }, new[] { BuildRow(fixture.Create<int>()) });

        await searchService.Search(new SearchRequestBuilder().Build(), null);

        await searchTrackingEventPublisher.Received(1).ProcessCoreMatchingStarted();
        await searchTrackingEventPublisher.Received(1).ProcessCoreMatchingEnded();
    }

    [Test]
    public async Task Search_SearchNotSplit_ScoresEachRowWithNoDuplicateRowCheck()
    {
        GivenDonorMismatchCount(0);
        var rows = fixture.CreateMany<int>(2).Select(donorId => BuildRow(donorId)).ToArray();
        GivenSubSearchRows(rows);

        await searchService.Search(new SearchRequestBuilder().Build(), null);

        scoredRows.Should().Equal(rows);
        searchLogger.DidNotReceive().SendTrace(
            Arg.Is<string>(message => message.StartsWith("Removed ")),
            Arg.Any<LogLevel>(),
            Arg.Any<Dictionary<string, string>>());
    }

    /// <summary>
    /// The required loci allow one mismatch each. A total of 0 gives one sub-search (the search is not split), 1 gives two, 2 gives three.
    /// </summary>
    private void GivenDonorMismatchCount(int donorMismatchCount)
    {
        matchCriteriaMapper.MapRequestToAlleleLevelMatchCriteria(default).ReturnsForAnyArgs(
            new AlleleLevelMatchCriteriaBuilder().WithDonorMismatchCount(donorMismatchCount).WithRequiredLociMatchCriteria(1).Build());
    }

    /// <summary>
    /// Call k of GetMatches returns the rows of sub-search k. A call after the last sub-search fails the test,
    /// so the test also fails if the match stream is read a second time.
    /// </summary>
    private void GivenSubSearchRows(params MatchResult[][] rowsPerSubSearch)
    {
        var callCount = 0;
        matchingService.GetMatches(default, default).ReturnsForAnyArgs(_ =>
            rowsPerSubSearch[callCount++].ToAsyncEnumerable());
    }

    /// <summary>
    /// Reads the match stream once and scores each row, as the real scoring service does.
    /// The ranking keeps the read order, or reverses it when <see cref="rankInReverseOrder"/> is set.
    /// </summary>
    private async Task<IEnumerable<MatchAndScoreResult>> ScoreLikeTheRealService(StreamingMatchResultsScoringRequest request)
    {
        await foreach (var row in request.MatchResults)
        {
            scoredRows.Add(row);
        }

        var rankedRows = rankInReverseOrder ? scoredRows.AsEnumerable().Reverse() : scoredRows;
        return rankedRows.Select(row => new MatchAndScoreResult { MatchResult = row }).ToList();
    }

    /// <summary>
    /// Each call builds a new row object. Rows of the same donor have equal HLA values, but not the same HLA object.
    /// </summary>
    private MatchResult BuildRow(int donorId, string otherHlaAtLocusA = null)
    {
        var builder = new MatchResultBuilder().WithDonorId(donorId);
        if (otherHlaAtLocusA != null)
        {
            builder = builder.WithHlaAtLocus(Locus.A, otherHlaAtLocusA);
        }

        var row = builder.Build();
        row.DonorInfo.DonorType = fixture.Create<DonorType>();
        return row;
    }
}
