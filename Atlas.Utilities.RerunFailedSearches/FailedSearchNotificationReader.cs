using Atlas.Client.Models.Search.Results;
using Azure.Messaging.ServiceBus;
using Newtonsoft.Json;

namespace Atlas.Utilities.RerunFailedSearches
{
    /// <summary>A failed search found on a results-notification topic.</summary>
    public record FailedNotification(string SearchRequestId, string? RepeatSearchRequestId, DateTimeOffset EnqueuedTimeUtc);

    public interface IFailedSearchNotificationReader
    {
        /// <summary>
        /// Peeks the given topic/subscription and returns every <see cref="SearchResultsNotification"/> that
        /// was unsuccessful and enqueued strictly after <paramref name="fromUtc"/>. Peeking does not consume the
        /// messages, so this is a safe read-only operation.
        /// </summary>
        Task<IReadOnlyCollection<FailedNotification>> GetFailedSince(string topic, string subscription, DateTimeOffset fromUtc);
    }

    public class FailedSearchNotificationReader : IFailedSearchNotificationReader
    {
        private readonly ServiceBusClient client;

        public FailedSearchNotificationReader(ServiceBusClient client)
        {
            this.client = client;
        }

        public async Task<IReadOnlyCollection<FailedNotification>> GetFailedSince(string topic, string subscription, DateTimeOffset fromUtc)
        {
            await using var receiver = client.CreateReceiver(topic, subscription);

            var failed = new List<FailedNotification>();

            // Enqueue time is only available on the raw received message, so we read it here rather than via the shared peeker.
            await foreach (var message in ServiceBusPeeking.PeekAll(receiver))
            {
                // Spec: only messages enqueued strictly after the input date.
                if (message.EnqueuedTime <= fromUtc)
                {
                    continue;
                }

                var notification = JsonConvert.DeserializeObject<SearchResultsNotification>(message.Body.ToString());
                if (notification is { WasSuccessful: false })
                {
                    failed.Add(new FailedNotification(
                        notification.SearchRequestId,
                        notification.RepeatSearchRequestId,
                        message.EnqueuedTime));
                }
            }

            return failed;
        }
    }
}
