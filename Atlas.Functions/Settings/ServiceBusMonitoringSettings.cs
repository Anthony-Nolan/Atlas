namespace Atlas.Functions.Settings;

/// <summary>Settings of the timer that records the message counts of each Service Bus subscription (ATL-618).</summary>
internal class ServiceBusMonitoringSettings
{
    /// <summary>
    /// The Azure Resource Manager resource id of the Service Bus namespace. The identity needs the Reader role on it.
    /// </summary>
    public string NamespaceResourceId { get; set; }

    /// <summary>
    /// The client id of the user-assigned managed identity that reads from Azure Resource Manager. When empty, the
    /// timer uses the developer's own Azure sign-in.
    /// </summary>
    public string ManagedIdentityClientId { get; set; }

    /// <summary>Connection string for the peek. The peek needs only the Listen right.</summary>
    public string PeekConnectionString { get; set; }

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
