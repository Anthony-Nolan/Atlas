using Atlas.Client.Models.Search.Requests;
using Atlas.MatchingAlgorithm.Common.Models;
using Atlas.RepeatSearch.Models;
using Azure.Messaging.ServiceBus;
using Newtonsoft.Json;

namespace Atlas.Utilities.RerunFailedSearches
{
    public interface IFailedSearchResubmitter
    {
        Task ResubmitSearch(string originalSearchIdentifier, string requestJson);

        Task ResubmitRepeatSearch(string repeatSearchIdentifier, string originalSearchIdentifier, string requestJson);

        /// <summary>
        /// Sends a copy of the matching results notification of a repeat search to the repeat search matching results topic, so
        /// that match prediction runs again on the results that the matching of the repeat search already uploaded. The body is not
        /// changed. <c>UsePrecomputedGenotypeSets</c> is not cleared, unlike in a resent request: match prediction reads it from the
        /// matching results file, so a value in the notification does not change what match prediction does.
        /// </summary>
        Task ResendRepeatSearchMatchingResultsNotification(MatchingResultsNotificationMessage notification);
    }

    /// <summary>
    /// Re-publishes a search directly onto the matching request topics, bypassing the Public API. The message
    /// shape (JSON body + application properties) mirrors <c>SearchServiceBusClient</c> /
    /// <c>RepeatSearchServiceBusClient</c> exactly so the existing consumers process it identically. The
    /// original search identifier is reused (not regenerated) so the re-run keeps the same identity.
    /// </summary>
    public class FailedSearchResubmitter : IFailedSearchResubmitter
    {
        private readonly ServiceBusClient client;
        private readonly RerunSettings settings;

        public FailedSearchResubmitter(ServiceBusClient client, RerunSettings settings)
        {
            this.client = client;
            this.settings = settings;
        }

        public async Task ResubmitSearch(string originalSearchIdentifier, string requestJson)
        {
            var searchRequest = JsonConvert.DeserializeObject<SearchRequest>(requestJson)
                ?? throw new InvalidOperationException($"Stored RequestJson for search {originalSearchIdentifier} did not deserialize to a SearchRequest.");
            ClearUsePrecomputedGenotypeSets(searchRequest);

            var identifiedRequest = new IdentifiedSearchRequest
            {
                Id = originalSearchIdentifier,
                SearchRequest = searchRequest
            };

            var message = new ServiceBusMessage(BinaryData.FromString(JsonConvert.SerializeObject(identifiedRequest)))
            {
                ApplicationProperties =
                {
                    { nameof(IdentifiedSearchRequest) + nameof(IdentifiedSearchRequest.Id), originalSearchIdentifier }
                }
            };

            await using var sender = client.CreateSender(settings.SearchRequestsTopic);
            await sender.SendMessageAsync(message);
        }

        public async Task ResubmitRepeatSearch(string repeatSearchIdentifier, string originalSearchIdentifier, string requestJson)
        {
            var repeatSearchRequest = JsonConvert.DeserializeObject<RepeatSearchRequest>(requestJson)
                ?? throw new InvalidOperationException($"Stored RequestJson for repeat search {repeatSearchIdentifier} did not deserialize to a RepeatSearchRequest.");
            var searchRequest = repeatSearchRequest.SearchRequest
                ?? throw new InvalidOperationException($"Stored RequestJson for repeat search {repeatSearchIdentifier} did not contain a SearchRequest.");
            ClearUsePrecomputedGenotypeSets(searchRequest);

            var identifiedRequest = new IdentifiedRepeatSearchRequest
            {
                RepeatSearchId = repeatSearchIdentifier,
                OriginalSearchId = originalSearchIdentifier,
                RepeatSearchRequest = repeatSearchRequest
            };

            var message = new ServiceBusMessage(BinaryData.FromString(JsonConvert.SerializeObject(identifiedRequest)));
            message.ApplicationProperties.Add("SearchRequestId", originalSearchIdentifier);
            message.ApplicationProperties.Add("RepeatSearchRequestId", repeatSearchIdentifier);

            await using var sender = client.CreateSender(settings.RepeatSearchRequestsTopic);
            await sender.SendMessageAsync(message);
        }

        public async Task ResendRepeatSearchMatchingResultsNotification(
            MatchingResultsNotificationMessage notification)
        {
            var message = new ServiceBusMessage(BinaryData.FromString(notification.Body));
            foreach (var (key, value) in notification.ApplicationProperties)
            {
                message.ApplicationProperties.Add(key, value);
            }

            await using var sender = client.CreateSender(settings.RepeatSearchMatchingResultsTopic);
            await sender.SendMessageAsync(message);
        }

        /// <summary>
        /// The stored request holds the value the Atlas Public API chose when it first accepted the search (ATL-535).
        /// A rerun does not pass through the Public API, so a stored <c>true</c> would skip the precompute switch, which
        /// may have been turned off since. Clearing it makes the rerun impute every donor live, which is always safe.
        /// </summary>
        private static void ClearUsePrecomputedGenotypeSets(SearchRequest searchRequest)
        {
            searchRequest.UsePrecomputedGenotypeSets = null;
        }
    }
}
