using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;
using TrackedSearchRequest = Atlas.SearchTracking.Data.Models.SearchRequest;

namespace Atlas.Utilities.RerunFailedSearches.Test;

[TestFixture]
public class RerunFailedSearchesRunnerTests
{
    private const string RepeatRequestJson = "{\"repeat\":true}";

    private IFailedSearchNotificationReader notificationReader;
    private IFailedSearchTrackingReader trackingReader;
    private IFailedSearchResubmitter resubmitter;
    private IRepeatSearchHistoryReader historyReader;
    private IMatchingResultsNotificationReader matchingNotificationReader;
    private RerunSettings settings;
    private StringWriter output;
    private RerunFailedSearchesRunner runner;

    private readonly Guid repeatSearchId = Guid.NewGuid();
    private readonly Guid originalSearchId = Guid.NewGuid();
    private readonly RerunInputs inputs = new() { FromDateUtc = DateTimeOffset.UtcNow.AddDays(-1), ForcedParallelMatchPredictionInRequest = false };

    [SetUp]
    public void SetUp()
    {
        notificationReader = Substitute.For<IFailedSearchNotificationReader>();
        trackingReader = Substitute.For<IFailedSearchTrackingReader>();
        resubmitter = Substitute.For<IFailedSearchResubmitter>();
        historyReader = Substitute.For<IRepeatSearchHistoryReader>();
        matchingNotificationReader = Substitute.For<IMatchingResultsNotificationReader>();
        settings = new RerunSettings();
        output = new StringWriter();

        notificationReader.GetFailedSince(settings.SearchResultsTopic, Arg.Any<string>(), Arg.Any<DateTimeOffset>())
            .Returns(Array.Empty<FailedNotification>());
        notificationReader.GetFailedSince(settings.RepeatSearchResultsTopic, Arg.Any<string>(), Arg.Any<DateTimeOffset>())
            .Returns(new[] { new FailedNotification(originalSearchId.ToString(), repeatSearchId.ToString(), DateTimeOffset.UtcNow) });
        trackingReader.GetRepeatSearches(Arg.Any<IReadOnlyCollection<RepeatSearchIdentifiers>>(), Arg.Any<bool>())
            .Returns(new List<TrackedSearchRequest>
            {
                new()
                {
                    SearchIdentifier = repeatSearchId,
                    OriginalSearchIdentifier = originalSearchId,
                    IsRepeatSearch = true,
                    RequestJson = RepeatRequestJson
                }
            });
        matchingNotificationReader
            .GetSuccessfulRepeatSearchNotifications(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>())
            .Returns(new Dictionary<string, MatchingResultsNotificationMessage>());

        runner = new RerunFailedSearchesRunner(
            notificationReader, trackingReader, resubmitter, historyReader, matchingNotificationReader, settings, output);
    }

    [TearDown]
    public void TearDown() => output.Dispose();

    [Test]
    public async Task Run_WhenRepeatSearchHasNoHistoryRecord_SendsRequestAgain()
    {
        GivenRecordedRepeatSearchIds();

        await runner.Run(inputs);

        await resubmitter.Received(1).ResubmitRepeatSearch(
            repeatSearchId.ToString(), originalSearchId.ToString(), RepeatRequestJson, inputs.ForcedParallelMatchPredictionInRequest);
        await resubmitter.DidNotReceiveWithAnyArgs().ResendRepeatSearchMatchingResultsNotification(default!, default);
        await matchingNotificationReader.DidNotReceiveWithAnyArgs().GetSuccessfulRepeatSearchNotifications(default!, default!, default!);
        output.ToString().Should().Contain($"re-submitting repeat {repeatSearchId}").And.Contain("request sent again");
    }

    [Test]
    public async Task Run_WhenRepeatSearchHasHistoryRecordAndNotificationIsInAudit_SendsNotificationAgainAndNotRequest()
    {
        GivenRecordedRepeatSearchIds(repeatSearchId.ToString());
        var notification = new MatchingResultsNotificationMessage(
            repeatSearchId.ToString(), "{}", new Dictionary<string, object>(), DateTimeOffset.UtcNow.AddHours(-1));
        matchingNotificationReader
            .GetSuccessfulRepeatSearchNotifications(
                settings.RepeatSearchMatchingResultsTopic,
                settings.ResultsAuditSubscription,
                Arg.Is<IReadOnlyCollection<string>>(ids => ids.Single() == repeatSearchId.ToString()))
            .Returns(new Dictionary<string, MatchingResultsNotificationMessage>(StringComparer.OrdinalIgnoreCase)
            {
                [repeatSearchId.ToString()] = notification
            });

        await runner.Run(inputs);

        await resubmitter.Received(1).ResendRepeatSearchMatchingResultsNotification(notification, inputs.ForcedParallelMatchPredictionInRequest);
        await resubmitter.DidNotReceiveWithAnyArgs().ResubmitRepeatSearch(default!, default!, default!, default);
        output.ToString().Should().Contain("sent again").And.Contain("only match prediction runs again")
            .And.NotContain("re-submitting");
    }

    [Test]
    public async Task Run_WhenRepeatSearchHasHistoryRecordAndNotificationIsNotInAudit_SendsNothingAndSaysSo()
    {
        GivenRecordedRepeatSearchIds(repeatSearchId.ToString());

        await runner.Run(inputs);

        await resubmitter.DidNotReceiveWithAnyArgs().ResubmitRepeatSearch(default!, default!, default!, default);
        await resubmitter.DidNotReceiveWithAnyArgs().ResendRepeatSearchMatchingResultsNotification(default!, default);
        output.ToString().Should().Contain($"SKIPPED repeat {repeatSearchId}").And.Contain("cannot be rerun automatically")
            .And.NotContain("re-submitting");
    }

    [Test]
    public async Task Run_WhenNoRepeatSearchIsTracked_DoesNotReadHistory()
    {
        trackingReader.GetRepeatSearches(Arg.Any<IReadOnlyCollection<RepeatSearchIdentifiers>>(), Arg.Any<bool>())
            .Returns(new List<TrackedSearchRequest>());

        await runner.Run(inputs);

        await historyReader.DidNotReceiveWithAnyArgs().GetRecordedRepeatSearchIds(default!);
    }

    private void GivenRecordedRepeatSearchIds(params string[] ids) =>
        historyReader.GetRecordedRepeatSearchIds(Arg.Any<IReadOnlyCollection<string>>())
            .Returns(ids.ToHashSet(StringComparer.OrdinalIgnoreCase));
}
