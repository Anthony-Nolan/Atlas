using System.Collections.Generic;
using System.Threading.Tasks;
using Atlas.Client.Models.Common.Requests;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo.TransferModels;
using Atlas.MatchingAlgorithm.Client.Models.Scoring;
using Atlas.MatchingAlgorithm.Data.Models.SearchResults;
using Atlas.MatchingAlgorithm.Services.Search.Scoring;
using Atlas.MatchingAlgorithm.Test.TestHelpers;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.Search.Scoring;

[TestFixture]
public class ScoringRequestServiceTests
{
    private Fixture fixture;
    private IDonorScoringService donorScoringService;
    private IScoringRequestService scoringRequestService;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        donorScoringService = Substitute.For<IDonorScoringService>();
        var logger = Substitute.For<IAtlasLogger>();

        scoringRequestService = new ScoringRequestService(donorScoringService, MapperProvider.Mapper, logger);
    }

    [Test]
    public async Task ScoreBatch_WhenDonorsShareATyping_ReturnsTheResultOfItsTypingForEachDonor()
    {
        var typing1 = CreateTyping();
        var typing2 = CreateTyping();
        var typing3 = CreateTyping();
        var result1 = fixture.Create<ScoreResult>();
        var result2 = fixture.Create<ScoreResult>();
        var result3 = fixture.Create<ScoreResult>();
        ScoringServiceReturns(new Dictionary<PhenotypeInfo<string>, ScoreResult>
        {
            { typing1, result1 },
            { typing2, result2 },
            { typing3, result3 },
        });
        var donor1 = DonorWithTyping(typing1);
        var donor2 = DonorWithTyping(typing2);
        var donor3 = DonorWithTyping(typing1);
        var donor4 = DonorWithTyping(typing3);

        var results = await scoringRequestService.ScoreBatch(BatchRequestFor(donor1, donor2, donor3, donor4));

        results.Should().BeEquivalentTo(
            new[]
            {
                ExpectedResult(donor1, result1),
                ExpectedResult(donor2, result2),
                ExpectedResult(donor3, result1),
                ExpectedResult(donor4, result3),
            },
            options => options.WithStrictOrdering());
    }

    [Test]
    public async Task ScoreBatch_WhenScoringOfATypingFails_ReturnsNullForEachDonorWithThatTyping()
    {
        var failedTyping = CreateTyping();
        var scoredTyping = CreateTyping();
        var scoredResult = fixture.Create<ScoreResult>();
        ScoringServiceReturns(new Dictionary<PhenotypeInfo<string>, ScoreResult>
        {
            { failedTyping, null },
            { scoredTyping, scoredResult },
        });
        var failedDonor1 = DonorWithTyping(failedTyping);
        var scoredDonor = DonorWithTyping(scoredTyping);
        var failedDonor2 = DonorWithTyping(failedTyping);

        var results = await scoringRequestService.ScoreBatch(BatchRequestFor(failedDonor1, scoredDonor, failedDonor2));

        results.Should().BeEquivalentTo(
            new[]
            {
                new DonorScoringResult { DonorId = failedDonor1.DonorId, ScoringResult = null },
                ExpectedResult(scoredDonor, scoredResult),
                new DonorScoringResult { DonorId = failedDonor2.DonorId, ScoringResult = null },
            },
            options => options.WithStrictOrdering());
    }

    private PhenotypeInfo<string> CreateTyping() => fixture.Create<PhenotypeInfoTransfer<string>>().ToPhenotypeInfo();

    private IdentifiedDonorHla DonorWithTyping(PhenotypeInfo<string> typing)
    {
        var transfer = typing.ToPhenotypeInfoTransfer();
        return new IdentifiedDonorHla
        {
            DonorId = fixture.Create<string>(),
            A = transfer.A,
            B = transfer.B,
            C = transfer.C,
            Dpb1 = transfer.Dpb1,
            Dqb1 = transfer.Dqb1,
            Drb1 = transfer.Drb1,
        };
    }

    private BatchScoringRequest BatchRequestFor(params IdentifiedDonorHla[] donors) => new()
    {
        PatientHla = fixture.Create<PhenotypeInfoTransfer<string>>(),
        ScoringCriteria = fixture.Create<ScoringCriteria>(),
        DonorsHla = donors,
    };

    private void ScoringServiceReturns(Dictionary<PhenotypeInfo<string>, ScoreResult> results) =>
        donorScoringService
            .ScoreDonorsHlaAgainstPatientHla(default, default, default)
            .ReturnsForAnyArgs(results);

    private static DonorScoringResult ExpectedResult(IdentifiedDonorHla donor, ScoreResult scoreResult) => new()
    {
        DonorId = donor.DonorId,
        ScoringResult = MapperProvider.Mapper.Map<ScoringResult>(scoreResult),
    };
}
