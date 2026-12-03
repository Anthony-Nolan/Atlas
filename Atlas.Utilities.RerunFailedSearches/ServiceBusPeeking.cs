using System.Runtime.CompilerServices;
using Azure.Messaging.ServiceBus;

namespace Atlas.Utilities.RerunFailedSearches;

internal static class ServiceBusPeeking
{
    private const int PeekBatchSize = 100;

    /// <summary>
    /// Peeks every message of the receiver's entity, in ascending sequence number order. Peeking does not consume the messages.
    /// </summary>
    public static async IAsyncEnumerable<ServiceBusReceivedMessage> PeekAll(
        ServiceBusReceiver receiver, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        long fromSequenceNumber = 0;

        while (true)
        {
            var batch = await receiver.PeekMessagesAsync(PeekBatchSize, fromSequenceNumber, cancellationToken);
            if (batch is null || batch.Count == 0)
            {
                yield break;
            }

            foreach (var message in batch)
            {
                yield return message;
            }

            fromSequenceNumber = batch.Max(m => m.SequenceNumber) + 1;
        }
    }
}
