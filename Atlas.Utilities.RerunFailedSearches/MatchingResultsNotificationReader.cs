using Azure.Messaging.ServiceBus;

namespace Atlas.Utilities.RerunFailedSearches;

/// <summary>
/// A copy of a matching results notification, as the repeat search sent it: its JSON body and its application properties.
/// </summary>
public record MatchingResultsNotificationMessage(
    string RepeatSearchRequestId,
    string Body,
    IReadOnlyDictionary<string, object> ApplicationProperties,
    DateTimeOffset EnqueuedTimeUtc);

public interface IMatchingResultsNotificationReader
{
    /// <summary>
    /// Peeks the given topic/subscription and returns, for each of the given repeat searches that is found, its first
    /// successful matching results notification: the message with the application properties <c>RepeatSearchRequestId</c>
    /// = the repeat search id and <c>WasSuccessful</c> = <c>true</c>. Peeking does not consume the messages.
    /// </summary>
    Task<IReadOnlyDictionary<string, MatchingResultsNotificationMessage>> GetSuccessfulRepeatSearchNotifications(
        string topic, string subscription, IReadOnlyCollection<string> repeatSearchIds);
}

public class MatchingResultsNotificationReader : IMatchingResultsNotificationReader
{
    private const string RepeatSearchRequestIdProperty = "RepeatSearchRequestId";
    private const string WasSuccessfulProperty = "WasSuccessful";

    private readonly ServiceBusClient client;

    public MatchingResultsNotificationReader(ServiceBusClient client)
    {
        this.client = client;
    }

    public async Task<IReadOnlyDictionary<string, MatchingResultsNotificationMessage>> GetSuccessfulRepeatSearchNotifications(
        string topic, string subscription, IReadOnlyCollection<string> repeatSearchIds)
    {
        var found = new Dictionary<string, MatchingResultsNotificationMessage>(StringComparer.OrdinalIgnoreCase);
        if (repeatSearchIds.Count == 0)
        {
            return found;
        }

        var wanted = repeatSearchIds.ToHashSet(StringComparer.OrdinalIgnoreCase);

        await using var receiver = client.CreateReceiver(topic, subscription);

        await foreach (var message in ServiceBusPeeking.PeekAll(receiver))
        {
            if (!message.ApplicationProperties.TryGetValue(RepeatSearchRequestIdProperty, out var idValue)
                || idValue is not string repeatSearchId
                || !wanted.Contains(repeatSearchId)
                || found.ContainsKey(repeatSearchId))
            {
                continue;
            }

            if (!message.ApplicationProperties.TryGetValue(WasSuccessfulProperty, out var successValue) || successValue is not true)
            {
                continue;
            }

            // Messages are peeked in the order they were sent, so the first one kept is the first notification of the repeat search.
            // Each delivery of a repeat search uploads its results to the same file, so a copy of any of its notifications makes
            // match prediction read the last upload.
            found[repeatSearchId] = new MatchingResultsNotificationMessage(
                repeatSearchId,
                message.Body.ToString(),
                new Dictionary<string, object>(message.ApplicationProperties),
                message.EnqueuedTime);
        }

        return found;
    }
}
