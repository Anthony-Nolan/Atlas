using Atlas.Client.Models.Search.Results.Matching;
using AutoFixture;
using AwesomeAssertions;
using Azure.Messaging.ServiceBus;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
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

    [TestCase(true)]
    [TestCase(false)]
    public void WithParallelMatchPrediction_SetsForcedValue(bool forced)
    {
        notification.SearchRequest.ParallelMatchPrediction = !forced;
        notificationJson = JsonConvert.SerializeObject(notification);

        var result = JsonConvert.DeserializeObject<MatchingResultsNotification>(
            FailedSearchResubmitter.WithParallelMatchPrediction(notificationJson, forced));

        result!.SearchRequest.ParallelMatchPrediction.Should().Be(forced);
    }

    [Test]
    public void WithParallelMatchPrediction_KeepsRestOfBody()
    {
        var forced = notification.SearchRequest.ParallelMatchPrediction != true;

        var result = JObject.Parse(FailedSearchResubmitter.WithParallelMatchPrediction(notificationJson, forced));

        var expected = JObject.Parse(notificationJson);
        expected["SearchRequest"]!["ParallelMatchPrediction"] = forced;
        JToken.DeepEquals(result, expected).Should().BeTrue();
    }

    [Test]
    public void WithParallelMatchPrediction_WhenNoSearchRequest_Throws()
    {
        notification.SearchRequest = null;
        notificationJson = JsonConvert.SerializeObject(notification);

        var act = () => FailedSearchResubmitter.WithParallelMatchPrediction(notificationJson, false);

        act.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public async Task ResendRepeatSearchMatchingResultsNotification_SendsToMatchingResultsTopicWithSameApplicationProperties()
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

        await new FailedSearchResubmitter(client, settings).ResendRepeatSearchMatchingResultsNotification(message, false);

        await sender.Received(1).SendMessageAsync(Arg.Any<ServiceBusMessage>(), Arg.Any<CancellationToken>());
        sent!.ApplicationProperties.Should().BeEquivalentTo(applicationProperties);
        sent.Body.ToString().Should().Be(FailedSearchResubmitter.WithParallelMatchPrediction(notificationJson, false));
    }
}
