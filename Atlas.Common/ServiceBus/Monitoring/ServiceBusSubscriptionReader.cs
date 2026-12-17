using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Azure.ResourceManager;
using Azure.ResourceManager.ServiceBus;

namespace Atlas.Common.ServiceBus.Monitoring;

/// <summary>The message counts of one topic subscription, at the time they were read.</summary>
public record SubscriptionMessageCounts(
    string TopicName,
    string SubscriptionName,
    long ActiveMessageCount,
    long DeadLetterMessageCount);

/// <summary>
/// Reads the message counts of the topic subscriptions of a Service Bus namespace. It never receives, locks or removes
/// a message.
/// </summary>
/// <remarks>
/// Azure Monitor splits the Service Bus message metrics by topic only, not by subscription (ATL-594), so the counts of
/// one subscription have to be read from the namespace. The reader reads the counts through Azure Resource Manager,
/// which needs the Reader role on the namespace. The peek needs the Listen right.
/// </remarks>
public interface IServiceBusSubscriptionReader
{
    Task<IReadOnlyCollection<string>> GetTopicNames();

    Task<IReadOnlyCollection<SubscriptionMessageCounts>> GetSubscriptionMessageCounts(string topicName);

    /// <summary>
    /// The enqueued time of the first message in the subscription, from a peek: the message is not locked.
    /// <c>null</c> when the subscription has no message.
    /// </summary>
    /// <remarks>
    /// A peek also returns a message that a reader holds now (locked), a deferred message, and a message that has
    /// expired and that Service Bus has not removed yet. So the message is not always one that a reader can get.
    /// </remarks>
    Task<DateTimeOffset?> PeekOldestMessageEnqueuedTime(string topicName, string subscriptionName);
}

public sealed class ServiceBusSubscriptionReader : IServiceBusSubscriptionReader, IAsyncDisposable
{
    private readonly ArmClient armClient;
    private readonly ResourceIdentifier namespaceId;
    private readonly ServiceBusNamespaceResource serviceBusNamespace;
    private readonly ServiceBusClient peekClient;

    public ServiceBusSubscriptionReader(ServiceBusSubscriptionReaderSettings settings)
        : this(
            new ArmClient(CreateCredential(settings.ManagedIdentityClientId)),
            new ResourceIdentifier(settings.NamespaceResourceId),
            new ServiceBusClient(settings.PeekConnectionString))
    {
    }

    internal ServiceBusSubscriptionReader(ArmClient armClient, ResourceIdentifier namespaceId, ServiceBusClient peekClient)
    {
        this.armClient = armClient;
        this.namespaceId = namespaceId;
        serviceBusNamespace = armClient.GetServiceBusNamespaceResource(namespaceId);
        this.peekClient = peekClient;
    }

    public async Task<IReadOnlyCollection<string>> GetTopicNames()
    {
        var topicNames = new List<string>();
        await foreach (var topic in serviceBusNamespace.GetServiceBusTopics().GetAllAsync())
        {
            topicNames.Add(topic.Data.Name);
        }

        return topicNames;
    }

    public async Task<IReadOnlyCollection<SubscriptionMessageCounts>> GetSubscriptionMessageCounts(string topicName)
    {
        var topicId = ServiceBusTopicResource.CreateResourceIdentifier(
            namespaceId.SubscriptionId,
            namespaceId.ResourceGroupName,
            namespaceId.Name,
            topicName);

        var counts = new List<SubscriptionMessageCounts>();
        await foreach (var subscription in armClient.GetServiceBusTopicResource(topicId).GetServiceBusSubscriptions().GetAllAsync())
        {
            counts.Add(ToMessageCounts(topicName, subscription.Data));
        }

        return counts;
    }

    public async Task<DateTimeOffset?> PeekOldestMessageEnqueuedTime(string topicName, string subscriptionName)
    {
        // A new receiver peeks from the start of the subscription. Disposing it closes its link.
        await using var receiver = peekClient.CreateReceiver(topicName, subscriptionName);
        var message = await receiver.PeekMessageAsync();
        return message?.EnqueuedTime;
    }

    public async ValueTask DisposeAsync()
    {
        await peekClient.DisposeAsync();
    }

    internal static SubscriptionMessageCounts ToMessageCounts(string topicName, ServiceBusSubscriptionData subscription)
    {
        var activeMessageCount = subscription.CountDetails?.ActiveMessageCount;
        var deadLetterMessageCount = subscription.CountDetails?.DeadLetterMessageCount;
        if (activeMessageCount == null || deadLetterMessageCount == null)
        {
            throw new InvalidOperationException(
                $"Azure Resource Manager returned no message counts for subscription {subscription.Name} of topic {topicName}");
        }

        return new SubscriptionMessageCounts(topicName, subscription.Name, activeMessageCount.Value, deadLetterMessageCount.Value);
    }

    internal static TokenCredential CreateCredential(string managedIdentityClientId)
    {
        // In Azure, the app's user-assigned identity signs in. Locally, with no client id, the developer signs in.
        return string.IsNullOrWhiteSpace(managedIdentityClientId)
            ? new DefaultAzureCredential()
            : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(managedIdentityClientId));
    }
}
