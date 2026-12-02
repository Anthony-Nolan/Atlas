using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;

namespace Atlas.Common.ServiceBus.Monitoring
{
    /// <summary>The message counts of one topic subscription, at the time they were read.</summary>
    public record SubscriptionMessageCounts(
        string TopicName,
        string SubscriptionName,
        long ActiveMessageCount,
        long DeadLetterMessageCount,
        DateTimeOffset AccessedAt);

    /// <summary>
    /// Reads the message counts of the topic subscriptions of a Service Bus namespace. It never receives, locks or removes
    /// a message.
    /// </summary>
    /// <remarks>
    /// Azure Monitor splits the Service Bus message metrics by topic only, not by subscription (ATL-594), so the counts of
    /// one subscription have to be read from the namespace. Reading them needs the Manage right.
    /// </remarks>
    public interface IServiceBusSubscriptionReader
    {
        Task<IReadOnlyCollection<string>> GetTopicNames();

        Task<IReadOnlyCollection<SubscriptionMessageCounts>> GetSubscriptionMessageCounts(string topicName);

        /// <summary>
        /// The enqueued time of the first message that a receiver would get from the subscription, from a peek: the
        /// message is not locked. <c>null</c> when the subscription has no such message.
        /// </summary>
        /// <remarks>
        /// A peek can also return a deferred message, or a message that has expired and that Service Bus has not removed
        /// yet.
        /// </remarks>
        Task<DateTimeOffset?> PeekOldestMessageEnqueuedTime(string topicName, string subscriptionName);
    }

    public sealed class ServiceBusSubscriptionReader : IServiceBusSubscriptionReader, IAsyncDisposable
    {
        private readonly ServiceBusAdministrationClient administrationClient;
        private readonly ServiceBusClient client;

        public ServiceBusSubscriptionReader(string connectionString)
        {
            administrationClient = new ServiceBusAdministrationClient(connectionString);
            client = new ServiceBusClient(connectionString);
        }

        public async Task<IReadOnlyCollection<string>> GetTopicNames()
        {
            var topicNames = new List<string>();
            await foreach (var topic in administrationClient.GetTopicsAsync())
            {
                topicNames.Add(topic.Name);
            }

            return topicNames;
        }

        public async Task<IReadOnlyCollection<SubscriptionMessageCounts>> GetSubscriptionMessageCounts(string topicName)
        {
            var counts = new List<SubscriptionMessageCounts>();
            await foreach (var subscription in administrationClient.GetSubscriptionsRuntimePropertiesAsync(topicName))
            {
                counts.Add(new SubscriptionMessageCounts(
                    subscription.TopicName,
                    subscription.SubscriptionName,
                    subscription.ActiveMessageCount,
                    subscription.DeadLetterMessageCount,
                    subscription.AccessedAt));
            }

            return counts;
        }

        public async Task<DateTimeOffset?> PeekOldestMessageEnqueuedTime(string topicName, string subscriptionName)
        {
            // A new receiver peeks from the start of the subscription. Disposing it closes its link.
            await using var receiver = client.CreateReceiver(topicName, subscriptionName);
            var message = await receiver.PeekMessageAsync();
            return message?.EnqueuedTime;
        }

        public async ValueTask DisposeAsync()
        {
            await client.DisposeAsync();
        }
    }
}
