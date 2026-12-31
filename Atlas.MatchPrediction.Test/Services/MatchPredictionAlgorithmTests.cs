using System.Collections.Generic;
using System.Threading.Tasks;
using Atlas.Client.Models.Search.Results.MatchPrediction;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.MatchPrediction.ApplicationInsights;
using Atlas.MatchPrediction.ExternalInterface;
using Atlas.MatchPrediction.ExternalInterface.Models.MatchProbability;
using HaplotypeFrequencySet = Atlas.MatchPrediction.ExternalInterface.Models.HaplotypeFrequencySet.HaplotypeFrequencySet;
using Atlas.MatchPrediction.Models;
using Atlas.MatchPrediction.Services.HaplotypeFrequencies;
using Atlas.MatchPrediction.Services.MatchProbability;
using Atlas.MatchPrediction.Services.Precompute;
using Atlas.MatchPrediction.Test.TestHelpers.Builders.MatchProbabilityInputs;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchPrediction.Test.Services
{
    [TestFixture]
    internal class MatchPredictionAlgorithmTests
    {
        private IMatchProbabilityService matchProbabilityService;
        private IGenotypeSetService genotypeSetService;
        private IHaplotypeFrequencyService haplotypeFrequencyService;
        private IMatchPredictionLogger<MatchProbabilityLoggingContext> logger;
        private IMatchPredictionAlgorithm matchPredictionAlgorithm;

        [SetUp]
        public void SetUp()
        {
            matchProbabilityService = Substitute.For<IMatchProbabilityService>();
            genotypeSetService = Substitute.For<IGenotypeSetService>();
            haplotypeFrequencyService = Substitute.For<IHaplotypeFrequencyService>();
            logger = Substitute.For<IMatchPredictionLogger<MatchProbabilityLoggingContext>>();
            matchPredictionAlgorithm = new MatchPredictionAlgorithm(
                matchProbabilityService,
                genotypeSetService,
                logger,
                haplotypeFrequencyService);

            haplotypeFrequencyService.GetSingleHaplotypeFrequencySet(default)
                .ReturnsForAnyArgs(new HaplotypeFrequencySet());

            var patientGenotypeSet = new SubjectGenotypeSet(false, new List<GenotypeAtDesiredResolutions>(), 0.1m);
            genotypeSetService.GetPatientGenotypeSet(default).ReturnsForAnyArgs(patientGenotypeSet);

            matchProbabilityService.CalculateMatchProbability(default, default).ReturnsForAnyArgs(
                new MatchProbabilityResult(new MatchProbabilityResponse(null, new HashSet<Locus>()), 0));
        }

        [Test]
        public async Task RunMatchPredictionAlgorithm_GetsPatientGenotypeSetAndPassesToCalculateMatchProbability()
        {
            var patientGenotypeSet = new SubjectGenotypeSet(false, new List<GenotypeAtDesiredResolutions>(), 0.1m);
            genotypeSetService.GetPatientGenotypeSet(default).ReturnsForAnyArgs(patientGenotypeSet);

            var input = SingleDonorMatchProbabilityInputBuilder.Valid.Build();
            await matchPredictionAlgorithm.RunMatchPredictionAlgorithm(input);

            await genotypeSetService.Received(1).GetPatientGenotypeSet(
                Arg.Any<SingleDonorMatchProbabilityInput>());
            await matchProbabilityService.Received(1).CalculateMatchProbability(
                Arg.Any<SingleDonorMatchProbabilityInput>(),
                Arg.Is<SubjectGenotypeSet>(x => ReferenceEquals(x, patientGenotypeSet)),
                Arg.Any<DonorGenotypeSetBatchContext>());
        }

        /// <summary>
        /// The standalone path (one call per donor, outside search) can never use a stored set, so it computes live with
        /// no lookup and sends no usage event, which would otherwise be one event per donor.
        /// </summary>
        [Test]
        public async Task RunMatchPredictionAlgorithm_ComputesLiveWithNoPrecomputeContext()
        {
            var input = SingleDonorMatchProbabilityInputBuilder.Valid.WithDonorId(5).Build();
            input.UsePrecomputedGenotypeSets = true;

            await matchPredictionAlgorithm.RunMatchPredictionAlgorithm(input);

            await matchProbabilityService.Received(1).CalculateMatchProbability(input, Arg.Any<SubjectGenotypeSet>(), null);
        }
    }
}
