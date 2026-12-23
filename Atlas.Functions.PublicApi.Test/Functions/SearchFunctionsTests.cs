using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Atlas.Client.Models.Search.Requests;
using Atlas.Common.ApplicationInsights;
using Atlas.Functions.PublicApi.Functions;
using Atlas.Functions.PublicApi.Settings;
using Atlas.Functions.PublicApi.Test.TestHelpers;
using Atlas.MatchingAlgorithm.Services.Search;
using Atlas.MatchPrediction.ExternalInterface;
using Atlas.MatchPrediction.ExternalInterface.Models.MatchProbability;
using Atlas.RepeatSearch.Services.Search;
using AwesomeAssertions;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.Functions.PublicApi.Test.Functions
{
    [TestFixture]
    public class SearchFunctionsTests
    {
        private ISearchDispatcher searchDispatcher;
        private IRepeatSearchDispatcher repeatSearchDispatcher;
        private IMatchPredictionValidator matchPredictionValidator;
        private IAtlasLogger logger;
        private Dictionary<string, string> loggedProps;

        [SetUp]
        public void SetUp()
        {
            searchDispatcher = Substitute.For<ISearchDispatcher>();
            repeatSearchDispatcher = Substitute.For<IRepeatSearchDispatcher>();
            matchPredictionValidator = Substitute.For<IMatchPredictionValidator>();
            logger = Substitute.For<IAtlasLogger>();
            loggedProps = null;
            logger.When(l => l.SendEvent(SearchFunctions.PrecomputedGenotypeSetsChosenEventName, Arg.Any<LogLevel>(), Arg.Any<Dictionary<string, string>>(), Arg.Any<Dictionary<string, double>>()))
                .Do(call => loggedProps = call.ArgAt<Dictionary<string, string>>(2));

            searchDispatcher.DispatchSearchWithTracking(Arg.Any<SearchRequest>()).Returns("search-id");
            repeatSearchDispatcher.DispatchSearchWithTracking(Arg.Any<RepeatSearchRequest>()).Returns("repeat-search-id");

            // Non-donor input validation is out of scope for these tests; treat every request as valid.
            matchPredictionValidator.ValidateMatchProbabilityNonDonorInput(Arg.Any<SingleDonorMatchProbabilityInput>())
                .Returns(new ValidationResult());
        }

        private SearchFunctions BuildFunctions(bool defaultParallelMatchPrediction) =>
            BuildFunctions(new SearchFunctionSettings { DefaultParallelMatchPrediction = defaultParallelMatchPrediction });

        private SearchFunctions BuildPrecomputeFunctions(bool defaultUsePrecomputedGenotypeSets) =>
            BuildFunctions(new SearchFunctionSettings { DefaultUsePrecomputedGenotypeSets = defaultUsePrecomputedGenotypeSets });

        private SearchFunctions BuildFunctions(SearchFunctionSettings settings) =>
            new(searchDispatcher, repeatSearchDispatcher, matchPredictionValidator, Options.Create(settings), logger);

        #region Search - explicit request value is honoured

        [Test]
        public async Task Search_WhenParallelMatchPredictionExplicitlyTrue_TakesParallelPath_EvenWhenServerSwitchOff()
        {
            // The switch would otherwise resolve the value to false.
            var functions = BuildFunctions(defaultParallelMatchPrediction: false);

            await functions.Search(RequestBuilders.ValidSearchRequest(parallelMatchPrediction: true).ToHttpRequest());

            await searchDispatcher.Received(1).DispatchSearchWithTracking(Arg.Is<SearchRequest>(r => r.ParallelMatchPrediction == true));
        }

        [Test]
        public async Task Search_WhenParallelMatchPredictionExplicitlyFalse_TakesLegacyPath_EvenWhenServerSwitchOn()
        {
            // The switch would otherwise resolve the value to true.
            var functions = BuildFunctions(defaultParallelMatchPrediction: true);

            await functions.Search(RequestBuilders.ValidSearchRequest(parallelMatchPrediction: false).ToHttpRequest());

            await searchDispatcher.Received(1).DispatchSearchWithTracking(Arg.Is<SearchRequest>(r => r.ParallelMatchPrediction == false));
        }

        #endregion

        #region Search - null takes the switch

        [Test]
        public async Task Search_WhenParallelMatchPredictionNull_AndServerSwitchOff_ResolvesToFalse()
        {
            var functions = BuildFunctions(defaultParallelMatchPrediction: false);

            await functions.Search(RequestBuilders.ValidSearchRequest(parallelMatchPrediction: null).ToHttpRequest());

            await searchDispatcher.Received(1).DispatchSearchWithTracking(Arg.Is<SearchRequest>(r => r.ParallelMatchPrediction == false));
        }

        [Test]
        public async Task Search_WhenParallelMatchPredictionNull_AndServerSwitchOn_ResolvesToTrue()
        {
            var functions = BuildFunctions(defaultParallelMatchPrediction: true);

            await functions.Search(RequestBuilders.ValidSearchRequest(parallelMatchPrediction: null).ToHttpRequest());

            await searchDispatcher.Received(1).DispatchSearchWithTracking(Arg.Is<SearchRequest>(r => r.ParallelMatchPrediction == true));
        }

        #endregion

        #region RepeatSearch - explicit request value is honoured

        [Test]
        public async Task RepeatSearch_WhenParallelMatchPredictionExplicitlyTrue_TakesParallelPath_EvenWhenServerSwitchOff()
        {
            var functions = BuildFunctions(defaultParallelMatchPrediction: false);

            await functions.RepeatSearch(RequestBuilders.ValidRepeatSearchRequest(parallelMatchPrediction: true).ToHttpRequest());

            await repeatSearchDispatcher.Received(1)
                .DispatchSearchWithTracking(Arg.Is<RepeatSearchRequest>(r => r.SearchRequest.ParallelMatchPrediction == true));
        }

        [Test]
        public async Task RepeatSearch_WhenParallelMatchPredictionExplicitlyFalse_TakesLegacyPath_EvenWhenServerSwitchOn()
        {
            var functions = BuildFunctions(defaultParallelMatchPrediction: true);

            await functions.RepeatSearch(RequestBuilders.ValidRepeatSearchRequest(parallelMatchPrediction: false).ToHttpRequest());

            await repeatSearchDispatcher.Received(1)
                .DispatchSearchWithTracking(Arg.Is<RepeatSearchRequest>(r => r.SearchRequest.ParallelMatchPrediction == false));
        }

        #endregion

        #region RepeatSearch - null takes the switch

        [Test]
        public async Task RepeatSearch_WhenParallelMatchPredictionNull_AndServerSwitchOff_ResolvesToFalse()
        {
            var functions = BuildFunctions(defaultParallelMatchPrediction: false);

            await functions.RepeatSearch(RequestBuilders.ValidRepeatSearchRequest(parallelMatchPrediction: null).ToHttpRequest());

            await repeatSearchDispatcher.Received(1)
                .DispatchSearchWithTracking(Arg.Is<RepeatSearchRequest>(r => r.SearchRequest.ParallelMatchPrediction == false));
        }

        [Test]
        public async Task RepeatSearch_WhenParallelMatchPredictionNull_AndServerSwitchOn_ResolvesToTrue()
        {
            var functions = BuildFunctions(defaultParallelMatchPrediction: true);

            await functions.RepeatSearch(RequestBuilders.ValidRepeatSearchRequest(parallelMatchPrediction: null).ToHttpRequest());

            await repeatSearchDispatcher.Received(1)
                .DispatchSearchWithTracking(Arg.Is<RepeatSearchRequest>(r => r.SearchRequest.ParallelMatchPrediction == true));
        }

        #endregion

        #region Precomputed genotype sets - chosen once, when the search is accepted

        [Test]
        public async Task Search_WithDefaultSettings_AndUsePrecomputedGenotypeSetsEmpty_UsesTheStoredSets()
        {
            var functions = BuildFunctions(new SearchFunctionSettings());

            await functions.Search(RequestBuilders.ValidSearchRequest(usePrecomputedGenotypeSets: null).ToHttpRequest());

            await searchDispatcher.Received(1).DispatchSearchWithTracking(Arg.Is<SearchRequest>(r => r.UsePrecomputedGenotypeSets == true));
        }

        [Test]
        public async Task Search_WhenUsePrecomputedGenotypeSetsIsSet_KeepsItAndIgnoresTheSwitch(
            [Values] bool requestValue,
            [Values] bool defaultUsePrecomputedGenotypeSets)
        {
            var functions = BuildPrecomputeFunctions(defaultUsePrecomputedGenotypeSets);

            await functions.Search(RequestBuilders.ValidSearchRequest(usePrecomputedGenotypeSets: requestValue).ToHttpRequest());

            await searchDispatcher.Received(1).DispatchSearchWithTracking(Arg.Is<SearchRequest>(r => r.UsePrecomputedGenotypeSets == requestValue));
            loggedProps["UsePrecomputedGenotypeSetsSource"].Should().Be("Request");
        }

        [Test]
        public async Task Search_WhenUsePrecomputedGenotypeSetsIsEmpty_TakesTheSwitch([Values] bool defaultUsePrecomputedGenotypeSets)
        {
            var functions = BuildPrecomputeFunctions(defaultUsePrecomputedGenotypeSets);

            await functions.Search(RequestBuilders.ValidSearchRequest(usePrecomputedGenotypeSets: null).ToHttpRequest());

            await searchDispatcher.Received(1)
                .DispatchSearchWithTracking(Arg.Is<SearchRequest>(r => r.UsePrecomputedGenotypeSets == defaultUsePrecomputedGenotypeSets));
            loggedProps["UsePrecomputedGenotypeSetsSource"].Should().Be("FeatureFlag");
        }

        [Test]
        public async Task Search_SendsOneEventWithTheChoiceAndTheSearchId()
        {
            var functions = BuildPrecomputeFunctions(defaultUsePrecomputedGenotypeSets: true);

            await functions.Search(RequestBuilders.ValidSearchRequest().ToHttpRequest());

            logger.Received(1).SendEvent(
                SearchFunctions.PrecomputedGenotypeSetsChosenEventName,
                Arg.Any<LogLevel>(),
                Arg.Any<Dictionary<string, string>>(),
                Arg.Any<Dictionary<string, double>>());
            loggedProps["SearchRequestId"].Should().Be("search-id");
            loggedProps["RepeatSearchRequestId"].Should().BeNull();
            loggedProps["UsePrecomputedGenotypeSets"].Should().Be("True");
        }

        [Test]
        public async Task Search_WhenTheEventFails_StillDispatchesAndReturnsTheSearchId()
        {
            logger.WhenForAnyArgs(l => l.SendEvent(default)).Do(_ => throw new Exception("app insights is down"));
            var functions = BuildPrecomputeFunctions(defaultUsePrecomputedGenotypeSets: true);

            var result = await functions.Search(RequestBuilders.ValidSearchRequest().ToHttpRequest());

            result.Should().BeOfType<JsonResult>();
            await searchDispatcher.Received(1).DispatchSearchWithTracking(Arg.Any<SearchRequest>());
            ((SearchInitiationResponse)((JsonResult)result).Value).SearchIdentifier.Should().Be("search-id");
        }

        [Test]
        public async Task RepeatSearch_WhenUsePrecomputedGenotypeSetsIsEmpty_ChoosesItAgainFromTheSwitch()
        {
            var functions = BuildPrecomputeFunctions(defaultUsePrecomputedGenotypeSets: true);
            var request = RequestBuilders.ValidRepeatSearchRequest(usePrecomputedGenotypeSets: null);

            await functions.RepeatSearch(request.ToHttpRequest());

            await repeatSearchDispatcher.Received(1)
                .DispatchSearchWithTracking(Arg.Is<RepeatSearchRequest>(r => r.SearchRequest.UsePrecomputedGenotypeSets == true));
            loggedProps["SearchRequestId"].Should().Be(request.OriginalSearchId);
            loggedProps["RepeatSearchRequestId"].Should().Be("repeat-search-id");
            loggedProps["UsePrecomputedGenotypeSetsSource"].Should().Be("FeatureFlag");
        }

        [Test]
        public async Task RepeatSearch_WhenUsePrecomputedGenotypeSetsIsSet_KeepsIt()
        {
            var functions = BuildPrecomputeFunctions(defaultUsePrecomputedGenotypeSets: true);

            await functions.RepeatSearch(RequestBuilders.ValidRepeatSearchRequest(usePrecomputedGenotypeSets: false).ToHttpRequest());

            await repeatSearchDispatcher.Received(1)
                .DispatchSearchWithTracking(Arg.Is<RepeatSearchRequest>(r => r.SearchRequest.UsePrecomputedGenotypeSets == false));
            loggedProps["UsePrecomputedGenotypeSetsSource"].Should().Be("Request");
        }

        #endregion
    }
}
