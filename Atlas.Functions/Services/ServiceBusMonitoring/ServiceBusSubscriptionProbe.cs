using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.ServiceBus.Monitoring;
using Atlas.Functions.Settings;
using Microsoft.Extensions.Options;

namespace Atlas.Functions.Services.ServiceBusMonitoring
{
    internal interface IServiceBusSubscriptionProbe
    {
        /// <summary>
        /// Reads the message counts of each topic subscription that is not ignored, and records them as metrics
        /// (see <see cref="IServiceBusSubscriptionMetrics"/>).
        /// </summary>
        /// <remarks>
        /// A failure to read one topic or one subscription is logged, and the run goes on with the next one. A failure to
        /// list the topics fails the run.
        /// </remarks>
        Task RecordSubscriptionMetrics();
    }

    internal class ServiceBusSubscriptionProbe : IServiceBusSubscriptionProbe
    {
        private readonly IServiceBusSubscriptionReader reader;
        private readonly IServiceBusSubscriptionMetrics metrics;
        private readonly IAtlasLogger logger;
        private readonly TimeProvider timeProvider;
        private readonly HashSet<string> ignoredSubscriptions;

        public ServiceBusSubscriptionProbe(
            IServiceBusSubscriptionReader reader,
            IServiceBusSubscriptionMetrics metrics,
            IAtlasLogger logger,
            TimeProvider timeProvider,
            IOptions<ServiceBusMonitoringSettings> settings)
        {
            this.reader = reader;
            this.metrics = metrics;
            this.logger = logger;
            this.timeProvider = timeProvider;
            ignoredSubscriptions = ParseIgnoredSubscriptions(settings.Value.IgnoredSubscriptions);
        }

        public async Task RecordSubscriptionMetrics()
        {
            var topicNames = await reader.GetTopicNames();

            foreach (var topicName in topicNames)
            {
                IReadOnlyCollection<SubscriptionMessageCounts> subscriptions;
                try
                {
                    subscriptions = await reader.GetSubscriptionMessageCounts(topicName);
                }
                catch (Exception exception)
                {
                    LogFailure(exception, topicName, subscriptionName: null);
                    continue;
                }

                foreach (var subscription in subscriptions.Where(s => !ignoredSubscriptions.Contains(s.SubscriptionName)))
                {
                    await RecordSubscription(subscription);
                }
            }
        }

        private async Task RecordSubscription(SubscriptionMessageCounts subscription)
        {
            var topicName = subscription.TopicName;
            var subscriptionName = subscription.SubscriptionName;
            var now = timeProvider.GetUtcNow();

            metrics.RecordActiveMessages(topicName, subscriptionName, subscription.ActiveMessageCount);
            metrics.RecordDeadLetterMessages(topicName, subscriptionName, subscription.DeadLetterMessageCount);
            metrics.RecordTimeSinceLastAccess(topicName, subscriptionName, SecondsSince(subscription.AccessedAt, now));

            if (subscription.ActiveMessageCount == 0)
            {
                return;
            }

            try
            {
                var oldestEnqueuedTime = await reader.PeekOldestMessageEnqueuedTime(topicName, subscriptionName);
                if (oldestEnqueuedTime.HasValue)
                {
                    metrics.RecordOldestMessageAge(topicName, subscriptionName, SecondsSince(oldestEnqueuedTime.Value, now));
                }
            }
            catch (Exception exception)
            {
                LogFailure(exception, topicName, subscriptionName);
            }
        }

        // The Service Bus clock and the app clock can differ by a little, so an age is never below 0.
        private static double SecondsSince(DateTimeOffset time, DateTimeOffset now) => Math.Max(0, (now - time).TotalSeconds);

        private void LogFailure(Exception exception, string topicName, string subscriptionName)
        {
            var props = new Dictionary<string, string> { { "Topic", topicName } };
            if (subscriptionName != null)
            {
                props["Subscription"] = subscriptionName;
            }

            logger.SendTrace(
                $"Could not read the Service Bus message counts of topic {topicName}" +
                (subscriptionName == null ? "" : $", subscription {subscriptionName}") +
                $": {exception.Message}",
                LogLevel.Warn,
                props);
        }

        private static HashSet<string> ParseIgnoredSubscriptions(string ignoredSubscriptions) =>
            (ignoredSubscriptions ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
