using Atlas.Client.Models.Search.Requests;
using System;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.RepeatSearch.Clients;
using Atlas.RepeatSearch.Models;
using Atlas.RepeatSearch.Validators;
using Atlas.SearchTracking.Common.ApplicationInsights;
using Atlas.SearchTracking.Common.Clients;
using FluentValidation;
using Atlas.SearchTracking.Common.Enums;
using Atlas.SearchTracking.Common.Models;
using Newtonsoft.Json;
using Atlas.MatchingAlgorithm.Helpers;
using Atlas.SearchTracking.Data.Models;

namespace Atlas.RepeatSearch.Services.Search
{
    public interface IRepeatSearchDispatcher
    {
        /// <summary>
        /// Validates the request and queues the repeat search. Sends no search tracking event.
        /// </summary>
        /// <returns>A unique identifier for the dispatched search request</returns>
        Task<string> DispatchSearch(RepeatSearchRequest matchingRequest);

        /// <summary>
        /// Validates the request, publishes the <see cref="SearchTrackingEventType.SearchRequested"/> event, and only then
        /// queues the repeat search, so search tracking always gets <c>SearchRequested</c> before any event of the search itself.
        /// If queueing fails, the exception is thrown on, and search tracking keeps a request with no attempts.
        /// </summary>
        /// <returns>A unique identifier for the dispatched search request</returns>
        Task<string> DispatchSearchWithTracking(RepeatSearchRequest matchingRequest);
    }

    public class RepeatSearchDispatcher : IRepeatSearchDispatcher
    {
        private readonly IRepeatSearchServiceBusClient repeatSearchServiceBusClient;
        private readonly ISearchTrackingServiceBusClient searchTrackingServiceBusClient;
        private readonly IAtlasLogger logger;

        public RepeatSearchDispatcher(
            IRepeatSearchServiceBusClient repeatSearchServiceBusClient,
            ISearchTrackingServiceBusClient searchTrackingServiceBusClient,
            IAtlasLogger logger)
        {
            this.repeatSearchServiceBusClient = repeatSearchServiceBusClient;
            this.searchTrackingServiceBusClient = searchTrackingServiceBusClient;
            this.logger = logger;
        }

        public async Task<string> DispatchSearch(RepeatSearchRequest matchingRequest)
        {
            var repeatSearchRequestId = await ValidateAndCreateId(matchingRequest);
            await PublishSearch(matchingRequest, repeatSearchRequestId);
            return repeatSearchRequestId;
        }

        public async Task<string> DispatchSearchWithTracking(RepeatSearchRequest matchingRequest)
        {
            var repeatSearchRequestId = await ValidateAndCreateId(matchingRequest);
            await PublishSearchRequestedEvent(matchingRequest, repeatSearchRequestId);
            await PublishSearch(matchingRequest, repeatSearchRequestId);
            return repeatSearchRequestId;
        }

        private static async Task<string> ValidateAndCreateId(RepeatSearchRequest matchingRequest)
        {
            await new RepeatSearchRequestValidator().ValidateAndThrowAsync(matchingRequest);
            return Guid.NewGuid().ToString();
        }

        private async Task PublishSearch(RepeatSearchRequest matchingRequest, string repeatSearchRequestId)
        {
            var identifiedRepeatSearchRequest = new IdentifiedRepeatSearchRequest
            {
                OriginalSearchId = matchingRequest.OriginalSearchId,
                RepeatSearchRequest = matchingRequest,
                RepeatSearchId = repeatSearchRequestId
            };
            await repeatSearchServiceBusClient.PublishToRepeatSearchRequestsTopic(identifiedRepeatSearchRequest);
        }

        private async Task PublishSearchRequestedEvent(RepeatSearchRequest repeatSearchRequest, string id)
        {
            var searchRequestedEvent = new SearchRequestedEvent
            {
                SearchIdentifier = new Guid(id),
                IsRepeatSearch = true,
                OriginalSearchIdentifier = new Guid(repeatSearchRequest.OriginalSearchId),
                RepeatSearchCutOffDate = repeatSearchRequest.SearchCutoffDate.Value.UtcDateTime,
                RequestJson = JsonConvert.SerializeObject(repeatSearchRequest),
                SearchCriteria = SearchTrackingEventHelper.GetSearchCriteria(repeatSearchRequest.SearchRequest),
                DonorType = repeatSearchRequest.SearchRequest.SearchDonorType.ToString(),
                RequestTimeUtc = DateTime.UtcNow,
                IsMatchPredictionRun = repeatSearchRequest.SearchRequest.RunMatchPrediction,
                AreBetterMatchesIncluded = repeatSearchRequest.SearchRequest.MatchCriteria.IncludeBetterMatches,
                DonorRegistryCodes = repeatSearchRequest.SearchRequest.DonorRegistryCodes
            };

            // Sent before the Service Bus message: the publish can fail after its retries, and then the search is not queued.
            logger.SendSearchTrackingEvent(searchRequestedEvent, SearchTrackingEventType.SearchRequested);
            await searchTrackingServiceBusClient.PublishSearchTrackingEvent(searchRequestedEvent, SearchTrackingEventType.SearchRequested);
        }
    }
}
