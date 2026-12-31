using Atlas.Client.Models.Search.Results.Matching;
using AutoFixture;
using AwesomeAssertions;
using Azure.Messaging.ServiceBus;
using Newtonsoft.Json;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.Utilities.RerunFailedSearches.Test;

[TestFixture]
public class FailedSearchResubmitterTests
{
    private Fixture fixture;
    private MatchingResultsNotification notification;
    private string notificationJson;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        notification = fixture.Create<MatchingResultsNotification>();
        notificationJson = JsonConvert.SerializeObject(notification);
    }

    [Test]
    public async Task ResendRepeatSearchMatchingResultsNotification_SendsAnUnchangedCopyToMatchingResultsTopic()
    {
        var settings = new RerunSettings { RepeatSearchMatchingResultsTopic = fixture.Create<string>() };
        var client = Substitute.For<ServiceBusClient>();
        var sender = Substitute.For<ServiceBusSender>();
        client.CreateSender(settings.RepeatSearchMatchingResultsTopic).Returns(sender);
        ServiceBusMessage? sent = null;
        await sender.SendMessageAsync(Arg.Do<ServiceBusMessage>(m => sent = m), Arg.Any<CancellationToken>());

        var applicationProperties = new Dictionary<string, object>
        {
            { nameof(MatchingResultsNotification.SearchRequestId), notification.SearchRequestId },
            { nameof(MatchingResultsNotification.RepeatSearchRequestId), notification.RepeatSearchRequestId },
            { nameof(MatchingResultsNotification.WasSuccessful), true },
            { nameof(MatchingResultsNotification.NumberOfResults), fixture.Create<int>() },
            { nameof(MatchingResultsNotification.ElapsedTime), fixture.Create<TimeSpan>() }
        };
        var message = new MatchingResultsNotificationMessage(
            notification.RepeatSearchRequestId, notificationJson, applicationProperties, fixture.Create<DateTimeOffset>());

        await new FailedSearchResubmitter(client, settings).ResendRepeatSearchMatchingResultsNotification(message);

        await sender.Received(1).SendMessageAsync(Arg.Any<ServiceBusMessage>(), Arg.Any<CancellationToken>());
        sent!.ApplicationProperties.Should().BeEquivalentTo(applicationProperties);
        sent.Body.ToString().Should().Be(notificationJson);
    }
}
