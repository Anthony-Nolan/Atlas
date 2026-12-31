using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Client.Models.Common.Results;
using Atlas.Client.Models.Search.Results.Matching.PerLocus;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo.TransferModels;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.HlaMetadataDictionary.Services.DataRetrieval;
using Atlas.HlaMetadataDictionary.Test.TestHelpers.Builders;
using Atlas.MatchingAlgorithm.ApplicationInsights.ContextAwareLogging;
using Atlas.MatchingAlgorithm.Common.Models.Scoring;
using Atlas.MatchingAlgorithm.Data.Models.SearchResults;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders;
using Atlas.MatchingAlgorithm.Services.Search;
using Atlas.MatchingAlgorithm.Services.Search.Scoring;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.Aggregation;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.AntigenMatching;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.Confidence;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.Grading;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.Ranking;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.SearchRequests;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.SearchResults;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.Search.Scoring;

[TestFixture]
public class MatchScoringServiceStreamScoringTests
{
    private static readonly Locus[] AllLoci = [Locus.A, Locus.B, Locus.C, Locus.Dpb1, Locus.Dqb1, Locus.Drb1];

    private Fixture fixture;
    private IGradingService gradingService;
    private ISearchTrackingEventPublisher searchTrackingEventPublisher;

    private IMatchScoringService scoringService;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();

        var scoringMetadataService = Substitute.For<IHlaScoringMetadataService>();
        gradingService = Substitute.For<IGradingService>();
        var confidenceService = Substitute.For<IConfidenceService>();
        var antigenMatchingService = Substitute.For<IAntigenMatchingService>();
        var rankingService = Substitute.For<IRankingService>();
        searchTrackingEventPublisher = Substitute.For<ISearchTrackingEventPublisher>();

        rankingService.RankSearchResults(Arg.Any<IEnumerable<MatchAndScoreResult>>())
            .Returns(callInfo => callInfo.Arg<IEnumerable<MatchAndScoreResult>>());

        gradingService.Score(default, default, default).ReturnsForAnyArgs(GradesOf(fixture.Create<MatchGrade>()));

        var confidence = new LocusScoreResult<MatchConfidence>(fixture.Create<MatchConfidence>());
        confidenceService.Score(default, default, default).ReturnsForAnyArgs(new LociInfo<LocusScoreResult<MatchConfidence>>(confidence));

        var antigenMatch = new LocusScoreResult<bool?>(fixture.Create<bool>());
        antigenMatchingService.Score(default, default, default).ReturnsForAnyArgs(new LociInfo<LocusScoreResult<bool?>>(antigenMatch));

        scoringService = new MatchScoringService(
            new HlaMetadataDictionaryBuilder().Using(scoringMetadataService),
            Substitute.For<IActiveHlaNomenclatureVersionAccessor>(),
            gradingService,
            confidenceService,
            antigenMatchingService,
            rankingService,
            Substitute.For<IMatchScoreCalculator>(),
            Substitute.For<IScoreResultAggregator>(),
            Substitute.For<IMatchingAlgorithmSearchLogger>(),
            Substitute.For<IDpb1TceGroupMatchCalculator>(),
            Substitute.For<IAtlasLogger>(),
            searchTrackingEventPublisher);
    }

    [Test]
    public async Task StreamScoring_DonorsShareTyping_ScoresTypingOnceAndReusesItsScore()
    {
        var grades = fixture.CreateMany<MatchGrade>(3).ToList();
        gradingService.Score(default, default, default).ReturnsForAnyArgs(GradesOf(grades[0]), GradesOf(grades[1]), GradesOf(grades[2]));

        var typingX = BuildTyping();
        var typingY = typingX.SetPosition(Locus.Dpb1, LocusPosition.One, fixture.Create<string>());
        var matchResults = new[] { BuildMatchResult(typingX), BuildMatchResult(typingY), BuildMatchResult(CopyOf(typingX)) };

        var results = (await scoringService.StreamScoring(BuildRequest(matchResults))).ToList();

        GradeAtA1(results[0]).Should().Be(grades[0]);
        GradeAtA1(results[1]).Should().Be(grades[1]);
        GradeAtA1(results[2]).Should().Be(grades[0]);
        results[2].ScoreResult.Should().BeSameAs(results[0].ScoreResult);
        gradingService.ReceivedWithAnyArgs(2).Score(default, default, default);
    }

    [Test]
    public async Task StreamScoring_NullNameAndEmptyName_ScoresThemAsDifferentTypings()
    {
        var typing = BuildTyping();
        var matchResults = new[]
        {
            BuildMatchResult(typing.SetPosition(Locus.C, LocusPosition.Two, null)),
            BuildMatchResult(typing.SetPosition(Locus.C, LocusPosition.Two, string.Empty))
        };

        await scoringService.StreamScoring(BuildRequest(matchResults));

        gradingService.ReceivedWithAnyArgs(2).Score(default, default, default);
    }

    [Test]
    public async Task StreamScoring_DonorsShareTyping_EachResultKeepsItsOwnMatchResultInStreamOrder()
    {
        var typing = BuildTyping();
        var matchResults = new[] { BuildMatchResult(typing), BuildMatchResult(CopyOf(typing)), BuildMatchResult(CopyOf(typing)) };

        var results = await scoringService.StreamScoring(BuildRequest(matchResults));

        results.Select(r => r.MatchResult).Should().Equal(matchResults);
    }

    [Test]
    public async Task StreamScoring_DonorsShareTyping_PublishesScoringStartedForEachDonor()
    {
        var typing = BuildTyping();
        var matchResults = new[] { BuildMatchResult(typing), BuildMatchResult(CopyOf(typing)), BuildMatchResult(CopyOf(typing)) };

        await scoringService.StreamScoring(BuildRequest(matchResults));

        await searchTrackingEventPublisher.Received(matchResults.Length).ProcessCoreScoringOneDonorStarted();
    }

    [Test]
    public async Task StreamScoring_CalledTwice_ScoresTypingAgainInSecondCall()
    {
        var request = BuildRequest([BuildMatchResult(BuildTyping())]);

        await scoringService.StreamScoring(request);
        await scoringService.StreamScoring(request);

        gradingService.ReceivedWithAnyArgs(2).Score(default, default, default);
    }

    private static LociInfo<LocusScoreResult<MatchGrade>> GradesOf(MatchGrade grade) =>
        new(new LocusScoreResult<MatchGrade>(grade));

    private static MatchGrade GradeAtA1(MatchAndScoreResult result) =>
        result.ScoreResult.ScoreDetailsAtLocusA.ScoreDetailsAtPosition1.MatchGrade;

    private StreamingMatchResultsScoringRequest BuildRequest(IEnumerable<MatchResult> matchResults) => new()
    {
        PatientHla = BuildTyping().ToPhenotypeInfoTransfer(),
        ScoringCriteria = ScoringCriteriaBuilder.ScoreAllLoci.Build(),
        MatchResults = matchResults.ToAsyncEnumerable()
    };

    private static MatchResult BuildMatchResult(PhenotypeInfo<string> typing)
    {
        var matchResult = new MatchResultBuilder().Build();
        matchResult.DonorInfo.HlaNames = typing;
        return matchResult;
    }

    private PhenotypeInfo<string> BuildTyping()
    {
        var typing = new PhenotypeInfo<string>();
        foreach (var locus in AllLoci)
        {
            typing = typing.SetLocus(locus, fixture.Create<string>(), fixture.Create<string>());
        }

        return typing;
    }

    /// <summary>
    /// Gives an equal typing in new objects, with new string instances, as matching gives each donor its own typing object.
    /// </summary>
    private static PhenotypeInfo<string> CopyOf(PhenotypeInfo<string> typing) =>
        new((locus, position) => typing.GetPosition(locus, position) is { } name ? new string(name.AsSpan()) : null);
}
