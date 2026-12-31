using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Client.Models.Common.Requests;
using Atlas.Client.Models.Search.Results.Matching.PerLocus;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.GeneticData.Hla.Models;
using Atlas.Common.GeneticData.Hla.Services;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo.TransferModels;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.HLATypings;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata.ScoringMetadata;
using Atlas.HlaMetadataDictionary.ExternalInterface.Settings;
using Atlas.HlaMetadataDictionary.InternalModels.MetadataTableRows;
using Atlas.HlaMetadataDictionary.Repositories.MetadataRepositories;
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
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.Search.Scoring;

/// <summary>
/// Scoring of a MAC or an allele string that has an allele with no G group: for example, a reserved name that was never
/// given a sequence. These tests use the real scoring lookup, grading and confidence on a substituted repository.
/// </summary>
[TestFixture]
internal class ScoringAlleleWithNoGGroupTests
{
    private Fixture fixture;
    private IHlaCategorisationService categoriser;
    private IAlleleNamesExtractor alleleNamesExtractor;
    private IMacDictionary macDictionary;
    private Dictionary<string, HlaMetadataTableRow> scoringRows;

    private string expressingAllele;
    private string otherAllele;
    private string alleleString;
    private string mac;

    private MatchScoringService scoringService;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        categoriser = Substitute.For<IHlaCategorisationService>();
        alleleNamesExtractor = Substitute.For<IAlleleNamesExtractor>();
        macDictionary = Substitute.For<IMacDictionary>();
        scoringRows = new Dictionary<string, HlaMetadataTableRow>();

        expressingAllele = AddAllele(fixture.Create<string>(), fixture.Create<string>());
        otherAllele = AddAllele(fixture.Create<string>(), fixture.Create<string>());
        var alleleWithNoGGroup = AddAllele(pGroup: null, gGroup: null);

        alleleString = fixture.Create<string>();
        categoriser.GetHlaTypingCategory(alleleString).Returns(HlaTypingCategory.AlleleStringOfNames);
        alleleNamesExtractor.GetAlleleNamesFromAlleleString(alleleString).Returns(new[] { alleleWithNoGGroup, expressingAllele });

        mac = fixture.Create<string>();
        categoriser.GetHlaTypingCategory(mac).Returns(HlaTypingCategory.NmdpCode);
        macDictionary.GetHlaFromMac(mac).Returns(new[] { alleleWithNoGGroup, expressingAllele });

        var repository = Substitute.For<IHlaScoringMetadataRepository>();
        repository.GetHlaMetadataRowIfExists(default, default, default, default).ReturnsForAnyArgs(call =>
            Task.FromResult(scoringRows.GetValueOrDefault(call.ArgAt<string>(1))));

        var cacheProvider = AppCacheBuilder.NewPersistentCacheProvider();
        var scoringMetadataService = new HlaScoringMetadataService(
            repository,
            Substitute.For<IAlleleNamesMetadataService>(),
            categoriser,
            alleleNamesExtractor,
            macDictionary,
            Substitute.For<IAlleleGroupExpander>(),
            cacheProvider,
            new HlaMetadataDictionarySettings());

        var versionAccessor = Substitute.For<IActiveHlaNomenclatureVersionAccessor>();
        versionAccessor.GetActiveHlaNomenclatureVersion().Returns(fixture.Create<string>());
        var scoringCache = new ScoringCache(cacheProvider, versionAccessor);

        var antigenMatchingService = Substitute.For<IAntigenMatchingService>();
        var antigenMatch = new LocusScoreResult<bool?>(fixture.Create<bool>());
        antigenMatchingService.Score(default, default, default).ReturnsForAnyArgs(new LociInfo<LocusScoreResult<bool?>>(antigenMatch));

        var rankingService = Substitute.For<IRankingService>();
        rankingService.RankSearchResults(Arg.Any<IEnumerable<MatchAndScoreResult>>())
            .Returns(call => call.Arg<IEnumerable<MatchAndScoreResult>>());

        scoringService = new MatchScoringService(
            new HlaMetadataDictionaryBuilder().Using<IHlaScoringMetadataService>(scoringMetadataService),
            versionAccessor,
            new GradingService(categoriser, scoringCache),
            new ConfidenceService(categoriser, new ConfidenceCalculator(), scoringCache),
            antigenMatchingService,
            rankingService,
            Substitute.For<IMatchScoreCalculator>(),
            Substitute.For<IScoreResultAggregator>(),
            Substitute.For<IMatchingAlgorithmSearchLogger>(),
            Substitute.For<IDpb1TceGroupMatchCalculator>(),
            Substitute.For<IAtlasLogger>(),
            Substitute.For<ISearchTrackingEventPublisher>());
    }

    [Test]
    public async Task StreamScoring_DonorTypingIsAlleleStringWithAlleleWithNoGGroup_ScoresThatDonorAndTheDonorsAfterIt()
    {
        var donorAfter = BuildMatchResult(Typing(expressingAllele, otherAllele));
        var matchResults = new[] { BuildMatchResult(Typing(alleleString, otherAllele)), donorAfter };

        var results = (await scoringService.StreamScoring(BuildRequest(Typing(expressingAllele, otherAllele), matchResults))).ToList();

        GradeAtA1(results[0]).Should().Be(MatchGrade.GGroup);
        results[1].MatchResult.Should().BeSameAs(donorAfter);
        results[1].ScoreResult.Should().NotBeNull();
    }

    [Test]
    public async Task StreamScoring_DonorTypingIsMacWithAlleleWithNoGGroup_ScoresThatDonorAndTheDonorsAfterIt()
    {
        var donorAfter = BuildMatchResult(Typing(expressingAllele, otherAllele));
        var matchResults = new[] { BuildMatchResult(Typing(mac, otherAllele)), donorAfter };

        var results = (await scoringService.StreamScoring(BuildRequest(Typing(expressingAllele, otherAllele), matchResults))).ToList();

        GradeAtA1(results[0]).Should().Be(MatchGrade.GGroup);
        results[1].MatchResult.Should().BeSameAs(donorAfter);
        results[1].ScoreResult.Should().NotBeNull();
    }

    [Test]
    public async Task StreamScoring_PatientTypingIsAlleleStringWithAlleleWithNoGGroup_ScoresTheDonor()
    {
        var matchResults = new[] { BuildMatchResult(Typing(expressingAllele, otherAllele)) };

        var results = (await scoringService.StreamScoring(BuildRequest(Typing(alleleString, otherAllele), matchResults))).ToList();

        results.Single().ScoreResult.Should().NotBeNull();
    }

    [Test]
    public async Task ScoreDonorsHlaAgainstPatientHla_DonorTypingIsAlleleStringWithAlleleWithNoGGroup_ScoresThatDonor()
    {
        var donorTyping = Typing(alleleString, otherAllele);

        var results = await scoringService.ScoreDonorsHlaAgainstPatientHla(
            new List<PhenotypeInfo<string>> { donorTyping },
            Typing(expressingAllele, otherAllele),
            ScoreLocusA());

        results[donorTyping].Should().NotBeNull();
    }

    /// <returns>The name of the new allele.</returns>
    private string AddAllele(string pGroup, string gGroup)
    {
        var alleleName = fixture.Create<string>();
        categoriser.GetHlaTypingCategory(alleleName).Returns(HlaTypingCategory.Allele);

        var scoringInfo = new SingleAlleleScoringInfo(alleleName, AlleleTypingStatus.GetDefaultStatus(), pGroup, gGroup);
        scoringRows[alleleName] = new HlaMetadataTableRow(new HlaScoringMetadata(Locus.A, alleleName, scoringInfo, TypingMethod.Molecular));

        return alleleName;
    }

    private static PhenotypeInfo<string> Typing(string position1AtA, string position2AtA) =>
        new PhenotypeInfo<string>().SetLocus(Locus.A, position1AtA, position2AtA);

    private static ScoringCriteria ScoreLocusA() =>
        ScoringCriteriaBuilder.New.With(x => x.LociToScore, new List<Locus> { Locus.A }).Build();

    private static StreamingMatchResultsScoringRequest BuildRequest(
        PhenotypeInfo<string> patientTyping,
        IEnumerable<MatchResult> matchResults) => new()
    {
        PatientHla = patientTyping.ToPhenotypeInfoTransfer(),
        ScoringCriteria = ScoreLocusA(),
        MatchResults = matchResults.ToAsyncEnumerable()
    };

    private static MatchResult BuildMatchResult(PhenotypeInfo<string> typing)
    {
        var matchResult = new MatchResultBuilder().Build();
        matchResult.DonorInfo.HlaNames = typing;
        return matchResult;
    }

    private static MatchGrade GradeAtA1(MatchAndScoreResult result) =>
        result.ScoreResult.ScoreDetailsAtLocusA.ScoreDetailsAtPosition1.MatchGrade;
}
