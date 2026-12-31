using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Atlas.Client.Models.Search.Results.Matching;
using MatchingAlgorithmFailureInfo = Atlas.Client.Models.Search.Results.Matching.MatchingAlgorithmFailureInfo;
using Atlas.Common.ApplicationInsights;
using Atlas.Functions.DurableFunctions.Search.Activity;
using Atlas.Functions.Exceptions;
using Atlas.Functions.Models;
using Atlas.SearchTracking.Common.Enums;
using Atlas.SearchTracking.Common.Models;
using AutoMapper;
using Microsoft.Azure.Functions.Worker;
using Microsoft.DurableTask;

namespace Atlas.Functions.DurableFunctions.Search.Orchestration
{
    /// <summary>
    /// Note that orchestration triggered functions will be run multiple times per-request scope, so need to follow the code constraints
    /// as documented by Microsoft https://docs.microsoft.com/en-us/azure/azure-functions/durable/durable-functions-code-constraints.
    /// Logging should be avoided in this function due to this.
    /// Any expensive or non-deterministic code should be called from an Activity function.
    /// </summary>
    public class SearchOrchestrationFunctions
    {
        private static readonly TaskOptions RetryOptions =
            new(new TaskRetryOptions(new RetryPolicy(5, TimeSpan.FromSeconds(5), backoffCoefficient: 2)));

        private readonly IAtlasLogger logger;
        private readonly IMapper mapper;
        private readonly SearchLoggingContext loggingContext;

        public SearchOrchestrationFunctions(ISearchLogger<SearchLoggingContext> logger,
            IMapper mapper,
            SearchLoggingContext loggingContext)
        {
            this.logger = logger;
            this.mapper = mapper;
            this.loggingContext = loggingContext;
        }

        [Function(nameof(SearchOrchestrator))]
        public async Task<SearchOrchestrationOutput> SearchOrchestrator([OrchestrationTrigger] TaskOrchestrationContext context)
        {
            var parameters = context.GetInput<SearchOrchestratorParameters>();
            var notification = parameters.MatchingResultsNotification;
            var requestInfo = mapper.Map<SearchRequestIdentifiers>(notification);
            var orchestrationStartTime = context.CurrentUtcDateTime;

            loggingContext.SearchRequestId = requestInfo.SearchRequestId;
            var trackingSearchIdentifier = new Guid(requestInfo.SearchRequestId);
            var originalSearchIdentifier = requestInfo.RepeatSearchRequestId != null
                ? new Guid(requestInfo.RepeatSearchRequestId)
                : (Guid?)null;

            // Matching algorithm failed — nothing further to orchestrate
            if (!notification.WasSuccessful)
            {
                await SendFailureNotification(context, requestInfo, "Matching Algorithm", notification.FailureInfo);
                return null;
            }

            // Dispatch to the ACA Worker and exit: the aggregator handles result persistence, log upload, and completion
            // tracking from here on
            await SendMatchPredictionProcessInitiatedAndHandleFailure(
                context, notification, requestInfo, orchestrationStartTime, trackingSearchIdentifier, originalSearchIdentifier);
            await PrepareAndDispatchParallelMatchPredictionBatches(
                context, notification, requestInfo, orchestrationStartTime, trackingSearchIdentifier, originalSearchIdentifier);

            // "return" populates the "output" property on the status check GET endpoint set up by the durable functions framework
            return new SearchOrchestrationOutput { MatchingDonorCount = notification.NumberOfResults ?? -1 };
        }

        [Function(nameof(RepeatSearchOrchestrator))]
        public async Task<SearchOrchestrationOutput> RepeatSearchOrchestrator([OrchestrationTrigger] TaskOrchestrationContext context)
        {
            var notification = context.GetInput<MatchingResultsNotification>();
            var requestInfo = mapper.Map<SearchRequestIdentifiers>(notification);
            var orchestrationStartTime = context.CurrentUtcDateTime;

            loggingContext.SearchRequestId = requestInfo.SearchRequestId;
            var trackingSearchIdentifier = new Guid(requestInfo.RepeatSearchRequestId);
            var originalSearchIdentifier = new Guid(requestInfo.SearchRequestId);

            // Matching algorithm failed — nothing further to orchestrate
            if (!notification.WasSuccessful)
            {
                await SendFailureNotification(context, requestInfo, "Matching Algorithm", notification.FailureInfo);
                return null;
            }

            // Dispatch to the ACA Worker and exit: the aggregator handles result persistence, log upload, and completion
            // tracking from here on
            await SendMatchPredictionProcessInitiatedAndHandleFailure(
                context, notification, requestInfo, orchestrationStartTime, trackingSearchIdentifier, originalSearchIdentifier);
            await PrepareAndDispatchParallelMatchPredictionBatches(
                context, notification, requestInfo, orchestrationStartTime, trackingSearchIdentifier, originalSearchIdentifier);

            // "return" populates the "output" property on the status check GET endpoint set up by the durable functions framework
            return new SearchOrchestrationOutput { MatchingDonorCount = notification.NumberOfResults ?? -1 };
        }

        /// <summary>
        /// Sends the <c>MatchPredictionStarted</c> search tracking event. If the activity still fails after its retries, reports the
        /// failure: logs the exception with the <see cref="MatchPredictionFailureStage.Orchestrator"/> stage, sends the failure
        /// notification to the search consumer, and sends the completed event, then re-throws.
        /// Without this, the orchestration would fail with no notification and no completed event.
        /// </summary>
        private async Task SendMatchPredictionProcessInitiatedAndHandleFailure(
            TaskOrchestrationContext context,
            MatchingResultsNotification notification,
            SearchRequestIdentifiers requestInfo,
            DateTime orchestrationStartTime,
            Guid trackingSearchIdentifier,
            Guid? originalSearchIdentifier)
        {
            try
            {
                await SendMatchPredictionProcessInitiated(context, new MatchPredictionProcessInitiatedParameters
                {
                    SearchIdentifier = trackingSearchIdentifier,
                    OriginalSearchIdentifier = originalSearchIdentifier,
                    InitiationTimeUtc = orchestrationStartTime,
                    IsPrecomputedMatchPrediction = notification.SearchRequest?.UsePrecomputedGenotypeSets == true
                });
            }
            catch (Exception e)
            {
                const MatchPredictionFailureStage stage = MatchPredictionFailureStage.Orchestrator;

                if (!context.IsReplaying)
                {
                    logger.SendException(e, LogLevel.Error, new Dictionary<string, string>
                    {
                        { "Stage", stage.ToString() },
                        { "SearchRequestId", requestInfo.SearchRequestId }
                    });
                }

                try
                {
                    await SendFailureNotification(context, requestInfo, stage.ToString());
                }
                finally
                {
                    // Sent even if the notification fails. Search Tracking has no match prediction row for this search, so it
                    // saves the failure on the search request only.
                    await SendMatchPredictionProcessCompleted(context, new MatchPredictionProcessCompletedParameters
                    {
                        SearchIdentifier = trackingSearchIdentifier,
                        OriginalSearchIdentifier = originalSearchIdentifier,
                        IsSuccessful = false,
                        FailureInfo = new MatchPredictionFailureInfo
                        {
                            Type = MatchPredictionFailureType.UnexpectedError,
                            Stage = stage,
                            ExceptionStacktrace = e.ToString(),
                            Message = e.Message
                        },
                        DonorsPerBatch = null,
                        TotalNumberOfBatches = null
                    });
                }

                throw;
            }
        }

        private async Task PrepareAndDispatchParallelMatchPredictionBatches(
            TaskOrchestrationContext context,
            MatchingResultsNotification notification,
            SearchRequestIdentifiers requestInfo,
            DateTime orchestrationStartTime,
            Guid trackingSearchIdentifier,
            Guid? originalSearchIdentifier)
        {
            try
            {
                await RunStageAndHandleFailures(
                    async () => await context.CallActivityAsync(
                        nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches),
                        new PrepareAndDispatchParallelMatchPredictionBatchesParameters
                        {
                            MatchingResultsNotification = notification,
                            SearchInitiatedTimeUtc = orchestrationStartTime,
                        },
                        RetryOptions),
                    context,
                    requestInfo,
                    MatchPredictionFailureStage.PrepareAndDispatchParallelMatchPredictionBatches
                );
            }
            catch (HandledOrchestrationException e)
            {
                // The aggregator sends the completion event only for a run that it finalises or abandons. A dispatch that failed
                // before it created its run has none, so the orchestrator sends the event here. If the run was created, the run
                // is abandoned later, and Search Tracking keeps that later completion event.
                await SendMatchPredictionProcessCompleted(context, new MatchPredictionProcessCompletedParameters
                {
                    SearchIdentifier = trackingSearchIdentifier,
                    OriginalSearchIdentifier = originalSearchIdentifier,
                    IsSuccessful = false,
                    FailureInfo = OrchestrationFailureInfo(e),
                    DonorsPerBatch = null,
                    TotalNumberOfBatches = null
                });

                throw;
            }

            context.SetCustomStatus(new OrchestrationStatus
            {
                LastCompletedStage = nameof(SearchActivityFunctions.PrepareAndDispatchParallelMatchPredictionBatches),
                ElapsedTimeOfStage = null,
            });
        }

        private async Task RunStageAndHandleFailures(
            Func<Task> runStage,
            TaskOrchestrationContext context,
            SearchRequestIdentifiers requestInfo,
            MatchPredictionFailureStage stage)
        {
            try
            {
                await runStage();
            }
            catch (Exception e)
            {
                if (!context.IsReplaying)
                {
                    logger.SendException(e, LogLevel.Error, new Dictionary<string, string>
                    {
                        { "Stage", stage.ToString() },
                        { "SearchRequestId", requestInfo.SearchRequestId }
                    });
                }
                await SendFailureNotification(context, requestInfo, stage.ToString());
                throw new HandledOrchestrationException(e, stage);
            }
        }

        private static MatchPredictionFailureInfo OrchestrationFailureInfo(HandledOrchestrationException e) =>
            new()
            {
                Type = MatchPredictionFailureType.OrchestrationError,
                Stage = e.Stage,
                Message = e.Message,
                ExceptionStacktrace = e.ToString()
            };

        private static async Task SendFailureNotification(
            TaskOrchestrationContext context,
            SearchRequestIdentifiers requestInfo,
            string stageReached,
            MatchingAlgorithmFailureInfo matchingAlgorithmFailureInfo = null)
        {
            await context.CallActivityAsync(
                nameof(SearchActivityFunctions.SendFailureNotification),
                new SendFailureNotificationParameters
                {
                    SearchRequestId = requestInfo.SearchRequestId,
                    RepeatSearchRequestId = requestInfo.RepeatSearchRequestId,
                    StageReached = stageReached,
                    MatchingAlgorithmFailureInfo = matchingAlgorithmFailureInfo
                },
                RetryOptions
            );

            context.SetCustomStatus($"Search failed, during stage: {stageReached}");
        }

        private static async Task SendMatchPredictionProcessInitiated(
            TaskOrchestrationContext context,
            MatchPredictionProcessInitiatedParameters parameters) =>
            await context.CallActivityAsync(
                nameof(SearchActivityFunctions.SendMatchPredictionProcessInitiated),
                parameters,
                RetryOptions
            );

        private static async Task SendMatchPredictionProcessCompleted(
            TaskOrchestrationContext context,
            MatchPredictionProcessCompletedParameters parameters) =>
            await context.CallActivityAsync(
                nameof(SearchActivityFunctions.SendMatchPredictionProcessCompleted),
                parameters,
                RetryOptions
            );
    }
}