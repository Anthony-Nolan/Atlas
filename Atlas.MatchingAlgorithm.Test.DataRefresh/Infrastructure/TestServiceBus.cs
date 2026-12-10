using Azure.Messaging.ServiceBus.Administration;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;

/// <summary>
/// The topics and subscriptions of a data refresh on the Service Bus emulator, created for one test and deleted after it.
/// Their names end with the id of the test, so a test never reads the messages of another. The subscriptions the apps
/// read have the settings terraform gives them, within the limits of the emulator; the test reads its own subscription
/// of each topic that the refresh reports to.
/// </summary>
internal sealed class TestServiceBus
{
    public const string TestSubscription = "in-process-test";

    private const string DataRefreshSubscription = "data-refresh";
    private const string PrecomputationSubscription = "precomputation-worker";
    private const string TransientASubscription = "matching-transient-a";
    private const string TransientBSubscription = "matching-transient-b";

    private readonly ServiceBusEntitySettings settings;
    private readonly ServiceBusAdministrationClient administration;

    public TestServiceBus(string administrationConnection, ServiceBusEntitySettings settings, string suffix)
    {
        this.settings = settings;
        administration = new ServiceBusAdministrationClient(administrationConnection);

        DataRefreshRequestsTopic = $"data-refresh-requests-{suffix}";
        CompletedDataRefreshJobsTopic = $"completed-data-refresh-jobs-{suffix}";
        PrecomputationRequestsTopic = $"donor-genotype-precomputation-requests-{suffix}";
        UpdatedSearchableDonorsTopic = $"updated-searchable-donors-{suffix}";
        AlertsTopic = $"alerts-{suffix}";
        NotificationsTopic = $"notifications-{suffix}";
    }

    public string DataRefreshRequestsTopic { get; }
    public string CompletedDataRefreshJobsTopic { get; }
    public string PrecomputationRequestsTopic { get; }
    public string UpdatedSearchableDonorsTopic { get; }
    public string AlertsTopic { get; }
    public string NotificationsTopic { get; }

    private IEnumerable<string> Topics =>
    [
        DataRefreshRequestsTopic, CompletedDataRefreshJobsTopic, PrecomputationRequestsTopic, UpdatedSearchableDonorsTopic,
        AlertsTopic, NotificationsTopic,
    ];

    /// <summary>The names of the Data Refresh function app.</summary>
    public IReadOnlyDictionary<string, string> DataRefreshSettings(string connection) => new Dictionary<string, string>
    {
        ["MessagingServiceBus:ConnectionString"] = connection,
        ["NotificationsServiceBus:ConnectionString"] = connection,
        ["DataRefresh:RequestsTopic"] = DataRefreshRequestsTopic,
        ["DataRefresh:RequestsTopicSubscription"] = DataRefreshSubscription,
        ["DataRefresh:CompletionTopic"] = CompletedDataRefreshJobsTopic,
        ["DataRefresh:Precompute:RequestsTopic"] = PrecomputationRequestsTopic,
        ["DataRefresh:Precompute:RequestsSubscription"] = PrecomputationSubscription,
        ["DataRefresh:DonorManagement:Topic"] = UpdatedSearchableDonorsTopic,
        ["DataRefresh:DonorManagement:SubscriptionForDbA"] = TransientASubscription,
        ["DataRefresh:DonorManagement:SubscriptionForDbB"] = TransientBSubscription,
        ["NotificationsServiceBus:AlertsTopic"] = AlertsTopic,
        ["NotificationsServiceBus:NotificationsTopic"] = NotificationsTopic,
    };

    /// <summary>The names of the precompute worker.</summary>
    public IReadOnlyDictionary<string, string> PrecomputeWorkerSettings(string connection) => new Dictionary<string, string>
    {
        ["MessagingServiceBus:ConnectionString"] = connection,
        ["PrecomputeWorker:RequestsTopic"] = PrecomputationRequestsTopic,
        ["PrecomputeWorker:RequestsSubscription"] = PrecomputationSubscription,
    };

    public async Task Create()
    {
        foreach (var topic in Topics)
        {
            await administration.CreateTopicAsync(new CreateTopicOptions(topic)
            {
                DefaultMessageTimeToLive = MessageTimeToLive,
            });
        }

        await CreateSubscription(DataRefreshRequestsTopic, DataRefreshSubscription, settings.MaxDeliveryCount, deadLetterOnExpiry: false);
        // Dead-lettered on expiry too, as terraform sets it: otherwise an expired batch message leaves its batch requested forever.
        await CreateSubscription(
            PrecomputationRequestsTopic, PrecomputationSubscription, settings.PrecomputationMaxDeliveryCount, deadLetterOnExpiry: true);
        await CreateSubscription(UpdatedSearchableDonorsTopic, TransientASubscription, settings.MaxDeliveryCount, deadLetterOnExpiry: true);
        await CreateSubscription(UpdatedSearchableDonorsTopic, TransientBSubscription, settings.MaxDeliveryCount, deadLetterOnExpiry: true);

        foreach (var topic in new[] { CompletedDataRefreshJobsTopic, AlertsTopic, NotificationsTopic })
        {
            await CreateSubscription(topic, TestSubscription, settings.MaxDeliveryCount, deadLetterOnExpiry: false);
        }
    }

    /// <summary>Deletes the topics, and with them their subscriptions. A topic that is not there is skipped.</summary>
    public async Task Delete()
    {
        foreach (var topic in Topics)
        {
            if (await administration.TopicExistsAsync(topic))
            {
                await administration.DeleteTopicAsync(topic);
            }
        }
    }

    private TimeSpan MessageTimeToLive => TimeSpan.FromMinutes(settings.MessageTimeToLiveMinutes);

    private async Task CreateSubscription(string topic, string subscription, int maxDeliveryCount, bool deadLetterOnExpiry)
    {
        await administration.CreateSubscriptionAsync(new CreateSubscriptionOptions(topic, subscription)
        {
            LockDuration = TimeSpan.FromSeconds(settings.LockDurationSeconds),
            MaxDeliveryCount = maxDeliveryCount,
            DefaultMessageTimeToLive = MessageTimeToLive,
            DeadLetteringOnMessageExpiration = deadLetterOnExpiry,
        });
    }
}
