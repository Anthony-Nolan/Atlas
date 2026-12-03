using Atlas.Client.Models.Search.Requests;
using Atlas.Client.Models.Search.Results.Matching;
using Atlas.MatchingAlgorithm.Common.Models;
using Atlas.RepeatSearch.Models;
using Azure.Messaging.ServiceBus;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Atlas.Utilities.RerunFailedSearches
{
    public interface IFailedSearchResubmitter
    {
        Task ResubmitSearch(string originalSearchIdentifier, string requestJson, bool forcedParallelMatchPrediction);

        Task ResubmitRepeatSearch(string repeatSearchIdentifier, string originalSearchIdentifier, string requestJson, bool forcedParallelMatchPrediction);

        /// <summary>
        /// Sends a copy of the matching results notification of a repeat search to the repeat search matching results topic, so
        /// that match prediction runs again on the results that the matching of the repeat search already uploaded.
        /// </summary>
        Task ResendRepeatSearchMatchingResultsNotification(MatchingResultsNotificationMessage notification, bool forcedParallelMatchPrediction);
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

        public async Task ResubmitSearch(string originalSearchIdentifier, string requestJson, bool forcedParallelMatchPrediction)
        {
            var searchRequest = JsonConvert.DeserializeObject<SearchRequest>(requestJson)
                ?? throw new InvalidOperationException($"Stored RequestJson for search {originalSearchIdentifier} did not deserialize to a SearchRequest.");
            searchRequest.ParallelMatchPrediction = forcedParallelMatchPrediction;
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

        public async Task ResubmitRepeatSearch(string repeatSearchIdentifier, string originalSearchIdentifier, string requestJson, bool forcedParallelMatchPrediction)
        {
            var repeatSearchRequest = JsonConvert.DeserializeObject<RepeatSearchRequest>(requestJson)
                ?? throw new InvalidOperationException($"Stored RequestJson for repeat search {repeatSearchIdentifier} did not deserialize to a RepeatSearchRequest.");
            var searchRequest = repeatSearchRequest.SearchRequest
                ?? throw new InvalidOperationException($"Stored RequestJson for repeat search {repeatSearchIdentifier} did not contain a SearchRequest.");
            searchRequest.ParallelMatchPrediction = forcedParallelMatchPrediction;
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

        public async Task ResendRepeatSearchMatchingResultsNotification(MatchingResultsNotificationMessage notification, bool forcedParallelMatchPrediction)
        {
            var body = WithParallelMatchPrediction(notification.Body, forcedParallelMatchPrediction);
            var message = new ServiceBusMessage(BinaryData.FromString(body));
            foreach (var (key, value) in notification.ApplicationProperties)
            {
                message.ApplicationProperties.Add(key, value);
            }

            await using var sender = client.CreateSender(settings.RepeatSearchMatchingResultsTopic);
            await sender.SendMessageAsync(message);
        }

        /// <summary>
        /// Match prediction chooses its path from <c>SearchRequest.ParallelMatchPrediction</c> in the matching results notification,
        /// so the forced value is written there. Only that value changes: the rest of the body stays as the repeat search sent it.
        /// <c>UsePrecomputedGenotypeSets</c> is not cleared, unlike in a resent request: match prediction reads it from the
        /// matching results file, which was written when the matching ran. Clearing it in the notification would not change what
        /// match prediction does; it would only make the search tracking record the wrong method.
        /// </summary>
        public static string WithParallelMatchPrediction(string notificationJson, bool forcedParallelMatchPrediction)
        {
            var notification = JObject.Parse(notificationJson);
            if (notification[nameof(MatchingResultsNotification.SearchRequest)] is not JObject searchRequest)
            {
                throw new InvalidOperationException("The matching results notification has no SearchRequest.");
            }

            searchRequest[nameof(SearchRequest.ParallelMatchPrediction)] = forcedParallelMatchPrediction;
            return notification.ToString(Formatting.None);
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
