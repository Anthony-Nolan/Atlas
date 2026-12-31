using Atlas.Client.Models.Search.Requests;
using Atlas.Client.Models.Search.Results.Matching;
using Atlas.Common.ApplicationInsights;
using Atlas.Functions.DurableFunctions.Search.Activity;
using Atlas.Functions.DurableFunctions.Search.Orchestration;
using Atlas.Functions.Exceptions;
using Atlas.Functions.Models;
using Atlas.Functions.Test.TestHelpers;
using Atlas.SearchTracking.Common.Enums;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.DurableTask;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.Functions.Test.Functions;

/// <summary>
/// Unit tests for the durable orchestrators, using a mocked <see cref="TaskOrchestrationContext"/>
/// (the officially recommended approach for the isolated worker model). These verify orchestration
/// control flow — which activities are scheduled, with what inputs — not replay/determinism semantics.
/// </summary>
[TestFixture]
internal class SearchOrchestrationFunctionsTests
{
    private ISearchLogger<SearchLoggingContext> logger;
    private TaskOrchestrationContext context;
    private SearchOrchestrationFunctions functions;
    private DateTime orchestrationStartTime;

    private Fixture fixture;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        logger = Substitute.For<ISearchLogger<SearchLoggingContext>>();
        context = Substitute.For<TaskOrchestrationContext>();
        orchestrationStartTime = fixture.Create<DateTime>();
        context.CurrentUtcDateTime.Returns(orchestrationStartTime);

        functions = new SearchOrchestrationFunctions(
            logger,
            MapperProvider.Mapper,
            new SearchLoggingContext());
    }

    [Test]
    public async Task SearchOrchestrator_WhenMatchingFailed_SendsFailureNotificationWithMatchingFailureInfo_AndStopsOrchestrating()
    {
        var notification = CreateNotification(wasSuccessful: false);
        SetUpSearchOrchestratorInput(notification);

        var output = await functions.SearchOrchestrator(context);

        output.Should().BeNull();
        await AssertActivityCalled<SendFailureNotificationParameters>(
            nameof(SearchActivityFunctions.SendFailureNotification),
            p => p.StageReached == "Matching Algorithm"
                 && p.SearchRequestId == notification.SearchRequestId
                 && ReferenceEquals(p.MatchingAlgorithmFailureInfo, notification.FailureInfo));
        context.Received(1).SetCustomStatus("Search failed, during stage: Matching Algorithm");
        await AssertActivityNotCalled(nameof(SearchActivityFunctions.SendMatchPredictionProcessInitiated));
    }

    // Success path: tracks initiation, dispatches the batches with the notification and start time, returns the matching
    // donor count and sets the custom status. The aggregator owns everything after the dispatch, so the orchestrator does
    // not send the completion. The null-donor-count edge and the dispatch-failure path have their own tests below.
    [TestCase(true)]
    [TestCase(false)]
    public async Task SearchOrchestrator_SuccessPath_TracksInitiationAndDispatchesBatches(bool usePrecomputedGenotypeSets)
    {
        var notification = CreateNotification(usePrecomputedGenotypeSets: usePrecomputedGenotypeSets);
        SetUpSearchOrchestratorInput(notification);
        var searchIdentifier = new Guid(notification.SearchRequestId);

        var output = await functions.SearchOrchestrator(context);

        await AssertActivityCalled<MatchPredictionProcessInitiatedParameters>(
            nameof(SearchActivityFunctions.SendMatchPredictionProcessInitiated),
            p => p.IsPrecomputedMatchPrediction == usePrecomputedGenotypeSets
                 && p.SearchIdentifier == searchIdentifier
                 && p.OriginalSearchIdentifier == null
                 && p.InitiationTimeUtc == orchestrationStartTime);
        await AssertActivityCalled<PrepareAndDispatchParallelMatchPredictionBatchesParameters>(
            nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches),
            p => ReferenceEquals(p.MatchingResultsNotification, notification)
                 && p.SearchInitiatedTimeUtc == orchestrationStartTime);
        output.MatchingDonorCount.Should().Be(notification.NumberOfResults!.Value);
        context.Received(1).SetCustomStatus(Arg.Is<object>(status =>
            status is OrchestrationStatus
            && ((OrchestrationStatus)status).LastCompletedStage == nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches)));

        await AssertActivityNotCalled(nameof(SearchActivityFunctions.SendMatchPredictionProcessCompleted));
    }

    [Test]
    public async Task SearchOrchestrator_WhenNumberOfResultsIsNull_ReturnsMinusOneDonorCount()
    {
        var notification = CreateNotification(hasNumberOfResults: false);
        SetUpSearchOrchestratorInput(notification);

        var output = await functions.SearchOrchestrator(context);

        output.MatchingDonorCount.Should().Be(-1);
    }

    [Test]
    public async Task SearchOrchestrator_WhenDispatchFails_SendsFailureNotificationAndFailedCompletion_AndThrowsHandledException()
    {
        var notification = CreateNotification();
        SetUpSearchOrchestratorInput(notification);
        SetUpFailedDispatch();
        var searchIdentifier = new Guid(notification.SearchRequestId);

        var act = () => functions.SearchOrchestrator(context);

        await act.Should().ThrowAsync<HandledOrchestrationException>();
        await AssertActivityCalled<SendFailureNotificationParameters>(
            nameof(SearchActivityFunctions.SendFailureNotification),
            p => p.StageReached == "PrepareAndDispatchParallelMatchPredictionBatches"
                 && p.SearchRequestId == notification.SearchRequestId);
        context.Received(1).SetCustomStatus(
            $"Search failed, during stage: {nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches)}");
        await AssertActivityCalled<MatchPredictionProcessCompletedParameters>(
            nameof(SearchActivityFunctions.SendMatchPredictionProcessCompleted),
            p => IsFailedDispatchCompletion(p)
                 && p.SearchIdentifier == searchIdentifier
                 && p.OriginalSearchIdentifier == null);
    }

    [Test]
    public async Task RepeatSearchOrchestrator_WhenDispatchFails_SendsFailedCompletionTrackingWithRepeatSearchIdentifiers()
    {
        var notification = CreateNotification(isRepeatSearch: true);
        context.GetInput<MatchingResultsNotification>().Returns(notification);
        SetUpFailedDispatch();
        var repeatSearchIdentifier = new Guid(notification.RepeatSearchRequestId);
        var originalSearchIdentifier = new Guid(notification.SearchRequestId);

        var act = () => functions.RepeatSearchOrchestrator(context);

        await act.Should().ThrowAsync<HandledOrchestrationException>();
        await AssertActivityCalled<SendFailureNotificationParameters>(
            nameof(SearchActivityFunctions.SendFailureNotification),
            p => p.StageReached == "PrepareAndDispatchParallelMatchPredictionBatches"
                 && p.SearchRequestId == notification.SearchRequestId
                 && p.RepeatSearchRequestId == notification.RepeatSearchRequestId);
        await AssertActivityCalled<MatchPredictionProcessCompletedParameters>(
            nameof(SearchActivityFunctions.SendMatchPredictionProcessCompleted),
            p => IsFailedDispatchCompletion(p)
                 && p.SearchIdentifier == repeatSearchIdentifier
                 && p.OriginalSearchIdentifier == originalSearchIdentifier);
    }

    [Test]
    public async Task SearchOrchestrator_WhenMatchPredictionStartedActivityFails_ReportsFailureWithOrchestratorStage_AndDoesNotDispatch()
    {
        var notification = CreateNotification();
        SetUpSearchOrchestratorInput(notification);
        var exception = SetUpFailedMatchPredictionProcessInitiated();
        var searchIdentifier = new Guid(notification.SearchRequestId);

        var act = () => functions.SearchOrchestrator(context);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(exception);
        logger.Received(1).SendException(
            exception,
            LogLevel.Error,
            Arg.Is<Dictionary<string, string>>(props =>
                props["Stage"] == nameof(MatchPredictionFailureStage.Orchestrator)
                && props["SearchRequestId"] == notification.SearchRequestId));
        await AssertActivityCalled<SendFailureNotificationParameters>(
            nameof(SearchActivityFunctions.SendFailureNotification),
            p => p.StageReached == nameof(MatchPredictionFailureStage.Orchestrator)
                 && p.SearchRequestId == notification.SearchRequestId
                 && p.RepeatSearchRequestId == null);
        context.Received(1).SetCustomStatus($"Search failed, during stage: {nameof(MatchPredictionFailureStage.Orchestrator)}");
        await AssertActivityCalled<MatchPredictionProcessCompletedParameters>(
            nameof(SearchActivityFunctions.SendMatchPredictionProcessCompleted),
            p => IsFailedInitiationCompletion(p, exception)
                 && p.SearchIdentifier == searchIdentifier
                 && p.OriginalSearchIdentifier == null);
        await AssertActivityNotCalled(nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches));
    }

    [Test]
    public async Task SearchOrchestrator_WhenMatchPredictionStartedActivityAndFailureNotificationFail_StillSendsFailedCompletion()
    {
        var notification = CreateNotification();
        SetUpSearchOrchestratorInput(notification);
        var exception = SetUpFailedMatchPredictionProcessInitiated();
        context.CallActivityAsync(
                Arg.Is<TaskName>(name => name.Name == nameof(SearchActivityFunctions.SendFailureNotification)),
                Arg.Any<object>(),
                Arg.Any<TaskOptions>())
            .Returns(Task.FromException(new InvalidOperationException(fixture.Create<string>())));

        var act = () => functions.SearchOrchestrator(context);

        await act.Should().ThrowAsync<InvalidOperationException>();
        await AssertActivityCalled<MatchPredictionProcessCompletedParameters>(
            nameof(SearchActivityFunctions.SendMatchPredictionProcessCompleted),
            p => IsFailedInitiationCompletion(p, exception));
    }

    [Test]
    public async Task RepeatSearchOrchestrator_WhenMatchPredictionStartedActivityFails_ReportsFailureWithRepeatSearchIdentifiers_AndDoesNotDispatch()
    {
        var notification = CreateNotification(isRepeatSearch: true);
        context.GetInput<MatchingResultsNotification>().Returns(notification);
        var exception = SetUpFailedMatchPredictionProcessInitiated();
        var repeatSearchIdentifier = new Guid(notification.RepeatSearchRequestId);
        var originalSearchIdentifier = new Guid(notification.SearchRequestId);

        var act = () => functions.RepeatSearchOrchestrator(context);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(exception);
        logger.Received(1).SendException(
            exception,
            LogLevel.Error,
            Arg.Is<Dictionary<string, string>>(props => props["Stage"] == nameof(MatchPredictionFailureStage.Orchestrator)));
        await AssertActivityCalled<SendFailureNotificationParameters>(
            nameof(SearchActivityFunctions.SendFailureNotification),
            p => p.StageReached == nameof(MatchPredictionFailureStage.Orchestrator)
                 && p.SearchRequestId == notification.SearchRequestId
                 && p.RepeatSearchRequestId == notification.RepeatSearchRequestId);
        await AssertActivityCalled<MatchPredictionProcessCompletedParameters>(
            nameof(SearchActivityFunctions.SendMatchPredictionProcessCompleted),
            p => IsFailedInitiationCompletion(p, exception)
                 && p.SearchIdentifier == repeatSearchIdentifier
                 && p.OriginalSearchIdentifier == originalSearchIdentifier);
        await AssertActivityNotCalled(nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches));
    }

    [Test]
    public async Task RepeatSearchOrchestrator_TracksWithRepeatSearchIdentifiers_AndDispatchesBatches()
    {
        var notification = CreateNotification(isRepeatSearch: true);
        context.GetInput<MatchingResultsNotification>().Returns(notification);
        var repeatSearchIdentifier = new Guid(notification.RepeatSearchRequestId);
        var originalSearchIdentifier = new Guid(notification.SearchRequestId);

        var output = await functions.RepeatSearchOrchestrator(context);

        await AssertActivityCalled<MatchPredictionProcessInitiatedParameters>(
            nameof(SearchActivityFunctions.SendMatchPredictionProcessInitiated),
            p => !p.IsPrecomputedMatchPrediction
                 && p.SearchIdentifier == repeatSearchIdentifier
                 && p.OriginalSearchIdentifier == originalSearchIdentifier);
        await AssertActivityCalled<PrepareAndDispatchParallelMatchPredictionBatchesParameters>(
            nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches),
            p => ReferenceEquals(p.MatchingResultsNotification, notification));
        output.MatchingDonorCount.Should().Be(notification.NumberOfResults!.Value);
        await AssertActivityNotCalled(nameof(SearchActivityFunctions.SendMatchPredictionProcessCompleted));
    }

    [Test]
    public async Task RepeatSearchOrchestrator_WhenMatchingFailed_SendsFailureNotificationWithBothIdentifiers_AndStopsOrchestrating()
    {
        var notification = CreateNotification(isRepeatSearch: true, wasSuccessful: false);
        context.GetInput<MatchingResultsNotification>().Returns(notification);

        var output = await functions.RepeatSearchOrchestrator(context);

        output.Should().BeNull();
        await AssertActivityCalled<SendFailureNotificationParameters>(
            nameof(SearchActivityFunctions.SendFailureNotification),
            p => p.StageReached == "Matching Algorithm"
                 && p.SearchRequestId == notification.SearchRequestId
                 && p.RepeatSearchRequestId == notification.RepeatSearchRequestId
                 && ReferenceEquals(p.MatchingAlgorithmFailureInfo, notification.FailureInfo));
        await AssertActivityNotCalled(nameof(SearchActivityFunctions.SendMatchPredictionProcessInitiated));
    }

    private MatchingResultsNotification CreateNotification(
        bool? usePrecomputedGenotypeSets = null,
        bool isRepeatSearch = false,
        bool wasSuccessful = true,
        bool hasNumberOfResults = true)
    {
        return fixture.Build<MatchingResultsNotification>()
            .With(n => n.SearchRequestId, Guid.NewGuid().ToString())
            .With(n => n.RepeatSearchRequestId, isRepeatSearch ? Guid.NewGuid().ToString() : null)
            .With(n => n.WasSuccessful, wasSuccessful)
            .With(n => n.NumberOfResults, hasNumberOfResults ? fixture.Create<int>() : (int?)null)
            .With(n => n.SearchRequest, new SearchRequest
            {
                UsePrecomputedGenotypeSets = usePrecomputedGenotypeSets
            })
            .Create();
    }

    private void SetUpSearchOrchestratorInput(MatchingResultsNotification notification)
    {
        context.GetInput<SearchOrchestratorParameters>().Returns(new SearchOrchestratorParameters
        {
            MatchingResultsNotification = notification
        });
    }

    private void SetUpFailedDispatch()
    {
        context.CallActivityAsync(
                Arg.Is<TaskName>(name => name.Name == nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches)),
                Arg.Any<object>(),
                Arg.Any<TaskOptions>())
            .Returns(Task.FromException(new InvalidOperationException(fixture.Create<string>())));
    }

    private InvalidOperationException SetUpFailedMatchPredictionProcessInitiated()
    {
        var exception = new InvalidOperationException(fixture.Create<string>());
        context.CallActivityAsync(
                Arg.Is<TaskName>(name => name.Name == nameof(SearchActivityFunctions.SendMatchPredictionProcessInitiated)),
                Arg.Any<object>(),
                Arg.Any<TaskOptions>())
            .Returns(Task.FromException(exception));
        return exception;
    }

    private static bool IsFailedInitiationCompletion(MatchPredictionProcessCompletedParameters parameters, Exception exception) =>
        !parameters.IsSuccessful
        && parameters.FailureInfo.Type == MatchPredictionFailureType.UnexpectedError
        && parameters.FailureInfo.Stage == MatchPredictionFailureStage.Orchestrator
        && parameters.FailureInfo.Message == exception.Message
        && parameters.DonorsPerBatch == null
        && parameters.TotalNumberOfBatches == null;

    private static bool IsFailedDispatchCompletion(MatchPredictionProcessCompletedParameters parameters) =>
        !parameters.IsSuccessful
        && parameters.FailureInfo.Type == MatchPredictionFailureType.OrchestrationError
        && parameters.FailureInfo.Stage == MatchPredictionFailureStage.PrepareAndDispatchParallelMatchPredictionBatches
        && parameters.DonorsPerBatch == null
        && parameters.TotalNumberOfBatches == null;

    private async Task AssertActivityCalled<TInput>(string activityName, Func<TInput, bool> inputMatches) =>
        await context.Received(1).CallActivityAsync(
            Arg.Is<TaskName>(name => name.Name == activityName),
            Arg.Is<object>(input => input is TInput && inputMatches((TInput)input)),
            Arg.Any<TaskOptions>());

    private async Task AssertActivityNotCalled(string activityName) =>
        await context.DidNotReceive().CallActivityAsync(
            Arg.Is<TaskName>(name => name.Name == activityName),
            Arg.Any<object>(),
            Arg.Any<TaskOptions>());
}
