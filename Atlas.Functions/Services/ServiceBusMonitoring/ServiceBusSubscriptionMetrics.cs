using Microsoft.ApplicationInsights;

namespace Atlas.Functions.Services.ServiceBusMonitoring
{
    /// <summary>
    /// The message counts of each Service Bus topic subscription, as Application Insights metrics.
    /// </summary>
    /// <remarks>
    /// Pre-aggregated metrics, split by the dimensions <c>Topic</c> and <c>Subscription</c>. Query:
    /// <c>customMetrics | where name startswith "ServiceBus."</c>, with <c>customDimensions.Topic</c> and
    /// <c>customDimensions.Subscription</c>. Each run of the timer tracks one value for each subscription, so use the
    /// <c>max</c> of a time bin, not the sum.
    /// </remarks>
    internal interface IServiceBusSubscriptionMetrics
    {
        void RecordActiveMessages(string topicName, string subscriptionName, long count);
        void RecordDeadLetterMessages(string topicName, string subscriptionName, long count);
        void RecordOldestMessageAge(string topicName, string subscriptionName, double seconds);
        void RecordTimeSinceLastAccess(string topicName, string subscriptionName, double seconds);
    }

    internal sealed class ServiceBusSubscriptionMetrics : IServiceBusSubscriptionMetrics
    {
        internal const string ActiveMessagesMetricName = "ServiceBus.ActiveMessages";
        internal const string DeadLetterMessagesMetricName = "ServiceBus.DeadLetterMessages";
        internal const string OldestMessageAgeMetricName = "ServiceBus.OldestMessageAgeSeconds";
        internal const string TimeSinceLastAccessMetricName = "ServiceBus.SecondsSinceLastAccess";

        // A metric id must always be used with the same dimensions.
        private const string TopicDimension = "Topic";
        private const string SubscriptionDimension = "Subscription";

        private readonly TelemetryClient telemetryClient;

        public ServiceBusSubscriptionMetrics(TelemetryClient telemetryClient)
        {
            this.telemetryClient = telemetryClient;
        }

        public void RecordActiveMessages(string topicName, string subscriptionName, long count) =>
            Track(ActiveMessagesMetricName, topicName, subscriptionName, count);

        public void RecordDeadLetterMessages(string topicName, string subscriptionName, long count) =>
            Track(DeadLetterMessagesMetricName, topicName, subscriptionName, count);

        public void RecordOldestMessageAge(string topicName, string subscriptionName, double seconds) =>
            Track(OldestMessageAgeMetricName, topicName, subscriptionName, seconds);

        public void RecordTimeSinceLastAccess(string topicName, string subscriptionName, double seconds) =>
            Track(TimeSinceLastAccessMetricName, topicName, subscriptionName, seconds);

        private void Track(string metricName, string topicName, string subscriptionName, double value)
        {
            telemetryClient.GetMetric(metricName, TopicDimension, SubscriptionDimension)
                .TrackValue(value, topicName, subscriptionName);
        }
    }
}
