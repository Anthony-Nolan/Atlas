using System;
using System.Threading.Tasks;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.MatchingAlgorithm.Clients.ServiceBus;
using Atlas.MatchingAlgorithm.Common.Models;
using Atlas.MatchingAlgorithm.Services.Search;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.SearchRequests;
using Atlas.SearchTracking.Common.Clients;
using Atlas.SearchTracking.Common.Enums;
using Atlas.SearchTracking.Common.Models;
using AwesomeAssertions;
using AwesomeAssertions.Extensions;
using FluentValidation;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;
using SearchRequest = Atlas.Client.Models.Search.Requests.SearchRequest;

namespace Atlas.MatchingAlgorithm.Test.Services.Search
{
    [TestFixture]
    public class SearchDispatcherTests
    {
        private ISearchServiceBusClient searchServiceBusClient;
        private ISearchTrackingServiceBusClient searchTrackingServiceBusClient;

        private SearchDispatcher searchDispatcher;

        [SetUp]
        public void SetUp()
        {
            searchServiceBusClient = Substitute.For<ISearchServiceBusClient>();
            searchTrackingServiceBusClient = Substitute.For<ISearchTrackingServiceBusClient>();

            searchDispatcher = new SearchDispatcher(searchServiceBusClient, searchTrackingServiceBusClient);
        }

        [Test]
        public async Task DispatchSearch_DispatchesSearchWithId()
        {
            await searchDispatcher.DispatchSearch(
                new SearchRequestBuilder()
                    .WithSearchHla(new PhenotypeInfo<string>("hla-type"))
                    .WithTotalMismatchCount(0)
                    .Build());

            await searchServiceBusClient.Received().PublishToSearchRequestsTopic(Arg.Is<IdentifiedSearchRequest>(r => r.Id != null));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DispatchSearch_WhenRequestIsInvalid_ThrowsAndPublishesNothing(bool withTracking)
        {
            var invalidSearchRequest = new SearchRequest();

            Assert.ThrowsAsync<ValidationException>(() => Dispatch(invalidSearchRequest, withTracking));

            searchServiceBusClient.ReceivedCalls().Should().BeEmpty();
            searchTrackingServiceBusClient.ReceivedCalls().Should().BeEmpty();
        }

        [TestCase(false, 0)]
        [TestCase(true, 1)]
        public async Task DispatchSearch_PublishesSearchRequestedOnlyWithTracking(bool withTracking, int expectedSearchRequestedEvents)
        {
            await Dispatch(BuildValidSearchRequest(), withTracking);

            await searchTrackingServiceBusClient.Received(expectedSearchRequestedEvents)
                .PublishSearchTrackingEvent(Arg.Any<SearchRequestedEvent>(), SearchTrackingEventType.SearchRequested);
            await searchServiceBusClient.Received(1).PublishToSearchRequestsTopic(Arg.Any<IdentifiedSearchRequest>());
        }

        [Test]
        public async Task DispatchSearchWithTracking_PublishesSearchRequestedBeforeTheSearch()
        {
            var id = await searchDispatcher.DispatchSearchWithTracking(BuildValidSearchRequest());

            Received.InOrder(() =>
            {
                searchTrackingServiceBusClient.PublishSearchTrackingEvent(
                    Arg.Is<SearchRequestedEvent>(e => e.SearchIdentifier == new Guid(id)), SearchTrackingEventType.SearchRequested);
                searchServiceBusClient.PublishToSearchRequestsTopic(Arg.Is<IdentifiedSearchRequest>(r => r.Id == id));
            });
        }

        [Test]
        public async Task DispatchSearchWithTracking_WhenQueueingFails_ThrowsAfterPublishingSearchRequested()
        {
            var queueingException = new Exception("search requests topic is down");
            searchServiceBusClient.PublishToSearchRequestsTopic(Arg.Any<IdentifiedSearchRequest>()).Returns(Task.FromException(queueingException));

            var act = () => searchDispatcher.DispatchSearchWithTracking(BuildValidSearchRequest());

            (await act.Should().ThrowAsync<Exception>()).Which.Should().BeSameAs(queueingException);
            await searchTrackingServiceBusClient.Received(1)
                .PublishSearchTrackingEvent(Arg.Any<SearchRequestedEvent>(), SearchTrackingEventType.SearchRequested);
        }

        [Test]
        public async Task DispatchSearchWithTracking_PublishesSearchRequestedEventForTheRequest()
        {
            var searchRequest = new SearchRequestBuilder()
                .WithSearchHla(new PhenotypeInfo<string>("hla-type"))
                .WithTotalMismatchCount(0)
                .WithBetterMatchesConfig(true)
                .WithMatchPredictionConfig(true)
                .WithDonorRegistryCodes(["A", "B"])
                .Build();

            SearchRequestedEvent actualSearchRequestedEvent = null;
            await searchTrackingServiceBusClient.PublishSearchTrackingEvent(
                Arg.Do<SearchRequestedEvent>(x => actualSearchRequestedEvent = x),
                Arg.Is(SearchTrackingEventType.SearchRequested));

            var id = await searchDispatcher.DispatchSearchWithTracking(searchRequest);

            var expectedSearchRequestedEvent = SearchRequestedEventBuilder.New.Build();
            expectedSearchRequestedEvent.SearchIdentifier = new Guid(id);
            expectedSearchRequestedEvent.RequestJson = JsonConvert.SerializeObject(searchRequest);
            actualSearchRequestedEvent.Should().BeEquivalentTo(expectedSearchRequestedEvent, options =>
            {
                options.Using<DateTime>(ctx => ctx.Subject.Should().BeCloseTo(ctx.Expectation, 1.Seconds())).WhenTypeIs<DateTime>();
                return options;
            });
        }

        private Task<string> Dispatch(SearchRequest searchRequest, bool withTracking) =>
            withTracking ? searchDispatcher.DispatchSearchWithTracking(searchRequest) : searchDispatcher.DispatchSearch(searchRequest);

        private static SearchRequest BuildValidSearchRequest() =>
            new SearchRequestBuilder()
                .WithSearchHla(new PhenotypeInfo<string>("hla-type"))
                .WithTotalMismatchCount(0)
                .Build();
    }
}