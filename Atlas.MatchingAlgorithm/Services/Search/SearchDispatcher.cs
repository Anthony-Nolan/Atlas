using System;
using System.Threading.Tasks;
using Atlas.Client.Models.Search.Requests;
using Atlas.Common.ApplicationInsights;
using Atlas.MatchingAlgorithm.Clients.ServiceBus;
using Atlas.MatchingAlgorithm.Common.Models;
using Atlas.MatchingAlgorithm.Helpers;
using Atlas.MatchingAlgorithm.Validators.SearchRequest;
using Atlas.SearchTracking.Common.ApplicationInsights;
using Atlas.SearchTracking.Common.Clients;
using Atlas.SearchTracking.Common.Enums;
using Atlas.SearchTracking.Common.Models;
using FluentValidation;
using Newtonsoft.Json;

namespace Atlas.MatchingAlgorithm.Services.Search
{
    public interface ISearchDispatcher
    {
        /// <summary>
        /// Validates the request and queues the search. Sends no search tracking event.
        /// </summary>
        /// <returns>A unique identifier for the dispatched search request</returns>
        Task<string> DispatchSearch(SearchRequest matchingRequest);

        /// <summary>
        /// Validates the request, publishes the <see cref="SearchTrackingEventType.SearchRequested"/> event, and only then
        /// queues the search, so search tracking always gets <c>SearchRequested</c> before any event of the search itself.
        /// If queueing fails, the exception is thrown on, and search tracking keeps a request with no attempts.
        /// </summary>
        /// <returns>A unique identifier for the dispatched search request</returns>
        Task<string> DispatchSearchWithTracking(SearchRequest matchingRequest);
    }

    public class SearchDispatcher : ISearchDispatcher
    {
        private readonly ISearchServiceBusClient searchServiceBusClient;
        private readonly ISearchTrackingServiceBusClient searchTrackingServiceBusClient;
        private readonly IAtlasLogger logger;

        public SearchDispatcher(
            ISearchServiceBusClient searchServiceBusClient,
            ISearchTrackingServiceBusClient searchTrackingServiceBusClient,
            IAtlasLogger logger)
        {
            this.searchServiceBusClient = searchServiceBusClient;
            this.searchTrackingServiceBusClient = searchTrackingServiceBusClient;
            this.logger = logger;
        }

        public async Task<string> DispatchSearch(SearchRequest matchingRequest)
        {
            var searchRequestId = await ValidateAndCreateId(matchingRequest);
            await PublishSearch(matchingRequest, searchRequestId);
            return searchRequestId;
        }

        public async Task<string> DispatchSearchWithTracking(SearchRequest matchingRequest)
        {
            var searchRequestId = await ValidateAndCreateId(matchingRequest);
            await PublishSearchRequestedEvent(matchingRequest, searchRequestId);
            await PublishSearch(matchingRequest, searchRequestId);
            return searchRequestId;
        }

        private static async Task<string> ValidateAndCreateId(SearchRequest matchingRequest)
        {
            await new SearchRequestValidator().ValidateAndThrowAsync(matchingRequest);
            return Guid.NewGuid().ToString();
        }

        private async Task PublishSearch(SearchRequest matchingRequest, string searchRequestId)
        {
            var identifiedSearchRequest = new IdentifiedSearchRequest
            {
                SearchRequest = matchingRequest,
                Id = searchRequestId
            };
            await searchServiceBusClient.PublishToSearchRequestsTopic(identifiedSearchRequest);
        }

        private async Task PublishSearchRequestedEvent(SearchRequest searchRequest, string id)
        {
            var searchRequestedEvent = new SearchRequestedEvent
            {
                SearchIdentifier = new Guid(id),
                IsRepeatSearch = false,
                OriginalSearchIdentifier = null,
                RepeatSearchCutOffDate = null,
                RequestJson = JsonConvert.SerializeObject(searchRequest),
                SearchCriteria = SearchTrackingEventHelper.GetSearchCriteria(searchRequest),
                DonorType = searchRequest.SearchDonorType.ToString(),
                RequestTimeUtc = DateTime.UtcNow,
                IsMatchPredictionRun = searchRequest.RunMatchPrediction,
                AreBetterMatchesIncluded = searchRequest.MatchCriteria.IncludeBetterMatches,
                DonorRegistryCodes = searchRequest.DonorRegistryCodes
            };

            // Sent before the Service Bus message: the publish can fail after its retries, and then the search is not queued.
            logger.SendSearchTrackingEvent(searchRequestedEvent, SearchTrackingEventType.SearchRequested);
            await searchTrackingServiceBusClient.PublishSearchTrackingEvent(searchRequestedEvent, SearchTrackingEventType.SearchRequested);
        }
    }
}