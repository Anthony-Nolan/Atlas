namespace Atlas.Functions.Settings
{
    /// <summary>Settings of the timer that records the message counts of each Service Bus subscription (ATL-618).</summary>
    internal class ServiceBusMonitoringSettings
    {
        /// <summary>
        /// Connection string of the namespace to read. It needs the Manage right: reading the counts of a subscription is
        /// a management operation.
        /// </summary>
        public string ConnectionString { get; set; }

        /// <summary>
        /// CRON schedule for the timer trigger (<c>RecordServiceBusSubscriptionMetrics</c>). Six-field NCrontab format.
        /// </summary>
        public string CronSchedule { get; set; }

        /// <summary>
        /// Comma-separated names of the subscriptions that no app reads on purpose, for example <c>audit</c>. The timer
        /// sends no metrics for them, on any topic. Not case-sensitive.
        /// </summary>
        public string IgnoredSubscriptions { get; set; }
    }
}
