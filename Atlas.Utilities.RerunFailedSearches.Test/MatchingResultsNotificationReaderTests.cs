using AutoFixture;
using AwesomeAssertions;
using Azure.Messaging.ServiceBus;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.Utilities.RerunFailedSearches.Test;

[TestFixture]
public class MatchingResultsNotificationReaderTests
{
    private const string Topic = "repeat-search-matching-results-ready";
    private const string Subscription = "audit";

    private Fixture fixture;
    private ServiceBusClient client;
    private ServiceBusReceiver receiver;
    private MatchingResultsNotificationReader reader;
    private string repeatSearchId;
    private long nextSequenceNumber;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        client = Substitute.For<ServiceBusClient>();
        receiver = Substitute.For<ServiceBusReceiver>();
        client.CreateReceiver(Topic, Subscription).Returns(receiver);
        reader = new MatchingResultsNotificationReader(client);
        repeatSearchId = fixture.Create<Guid>().ToString();
        nextSequenceNumber = 1;
    }

    [TearDown]
    public async Task TearDown()
    {
        await receiver.DisposeAsync();
        await client.DisposeAsync();
    }

    [Test]
    public async Task GetSuccessfulRepeatSearchNotifications_KeepsFirstSuccessfulMessageOfRepeatSearch()
    {
        var first = Message(repeatSearchId, true);
        var second = Message(repeatSearchId, true);
        GivenPeekedMessages(first, second);

        var result = await reader.GetSuccessfulRepeatSearchNotifications(Topic, Subscription, new[] { repeatSearchId });

        var notification = result[repeatSearchId];
        notification.Body.Should().Be(first.Body.ToString());
        notification.EnqueuedTimeUtc.Should().Be(first.EnqueuedTime);
        notification.ApplicationProperties.Should().BeEquivalentTo(first.ApplicationProperties);
    }

    [Test]
    public async Task GetSuccessfulRepeatSearchNotifications_ReadsAllPeekedPages()
    {
        var messages = Enumerable.Range(0, 3).Select(_ => Message(fixture.Create<Guid>().ToString(), true)).ToList();
        var wanted = Message(repeatSearchId, true);
        GivenPeekedPages(messages.Take(2).ToArray(), messages.Skip(2).Append(wanted).ToArray());

        var result = await reader.GetSuccessfulRepeatSearchNotifications(Topic, Subscription, new[] { repeatSearchId });

        result[repeatSearchId].Body.Should().Be(wanted.Body.ToString());
    }

    [Test]
    public async Task GetSuccessfulRepeatSearchNotifications_SkipsFailedOtherAndUnmarkedMessages()
    {
        GivenPeekedMessages(
            Message(repeatSearchId, false),
            Message(fixture.Create<Guid>().ToString(), true),
            Message(null, true),
            Message(repeatSearchId, null));

        var result = await reader.GetSuccessfulRepeatSearchNotifications(Topic, Subscription, new[] { repeatSearchId });

        result.Should().BeEmpty();
    }

    [Test]
    public async Task GetSuccessfulRepeatSearchNotifications_MatchesIdWithoutCase()
    {
        var message = Message(repeatSearchId.ToUpperInvariant(), true);
        GivenPeekedMessages(message);

        var result = await reader.GetSuccessfulRepeatSearchNotifications(Topic, Subscription, new[] { repeatSearchId });

        result.Should().ContainKey(repeatSearchId);
        result[repeatSearchId].Body.Should().Be(message.Body.ToString());
    }

    [Test]
    public async Task GetSuccessfulRepeatSearchNotifications_WhenNoIds_DoesNotPeek()
    {
        var result = await reader.GetSuccessfulRepeatSearchNotifications(Topic, Subscription, Array.Empty<string>());

        result.Should().BeEmpty();
        client.DidNotReceive().CreateReceiver(Arg.Any<string>(), Arg.Any<string>());
    }

    private ServiceBusReceivedMessage Message(string? messageRepeatSearchId, bool? wasSuccessful)
    {
        var properties = new Dictionary<string, object>
        {
            { "SearchRequestId", fixture.Create<Guid>().ToString() }
        };
        if (messageRepeatSearchId != null)
        {
            properties.Add("RepeatSearchRequestId", messageRepeatSearchId);
        }
        if (wasSuccessful.HasValue)
        {
            properties.Add("WasSuccessful", wasSuccessful.Value);
        }

        var sequenceNumber = nextSequenceNumber++;
        return ServiceBusModelFactory.ServiceBusReceivedMessage(
            body: BinaryData.FromString(fixture.Create<string>()),
            properties: properties,
            sequenceNumber: sequenceNumber,
            enqueuedTime: DateTimeOffset.UtcNow.AddMinutes(sequenceNumber));
    }

    private void GivenPeekedMessages(params ServiceBusReceivedMessage[] messages) => GivenPeekedPages(messages);

    private void GivenPeekedPages(params ServiceBusReceivedMessage[][] pages)
    {
        receiver.PeekMessagesAsync(Arg.Any<int>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<ServiceBusReceivedMessage>());

        long fromSequenceNumber = 0;
        foreach (var page in pages)
        {
            receiver.PeekMessagesAsync(Arg.Any<int>(), fromSequenceNumber, Arg.Any<CancellationToken>())
                .Returns(page);
            fromSequenceNumber = page.Max(m => m.SequenceNumber) + 1;
        }
    }
}
