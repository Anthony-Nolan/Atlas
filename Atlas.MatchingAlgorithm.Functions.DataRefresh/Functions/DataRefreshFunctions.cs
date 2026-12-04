using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Atlas.Common.Utils;
using Atlas.MatchingAlgorithm.ApplicationInsights.ContextAwareLogging;
using Atlas.MatchingAlgorithm.Client.Models.DataRefresh;
using Atlas.MatchingAlgorithm.Models.DataRefresh;
using Atlas.MatchingAlgorithm.Services.DataRefresh;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Newtonsoft.Json;

namespace Atlas.MatchingAlgorithm.Functions.DataRefresh.Functions
{
    public class DataRefreshFunctions
    {
        private readonly IDataRefreshRequester dataRefreshRequester;
        private readonly IDataRefreshOrchestrator dataRefreshOrchestrator;
        private readonly IDataRefreshCleanupService dataRefreshCleanupService;
        private readonly IDataRefreshWatchdog dataRefreshWatchdog;
        private readonly IPausedDataRefreshResolver pausedDataRefreshResolver;
        private readonly IMatchingAlgorithmImportLogger logger;

        public DataRefreshFunctions(
            IDataRefreshRequester dataRefreshRequester,
            IDataRefreshOrchestrator dataRefreshOrchestrator,
            IDataRefreshCleanupService dataRefreshCleanupService,
            IDataRefreshWatchdog dataRefreshWatchdog,
            IPausedDataRefreshResolver pausedDataRefreshResolver,
            IMatchingAlgorithmImportLogger logger)
        {
            this.dataRefreshRequester = dataRefreshRequester;
            this.dataRefreshOrchestrator = dataRefreshOrchestrator;
            this.dataRefreshCleanupService = dataRefreshCleanupService;
            this.dataRefreshWatchdog = dataRefreshWatchdog;
            this.pausedDataRefreshResolver = pausedDataRefreshResolver;
            this.logger = logger;
        }

        /// <summary>
        /// Requests a data refresh according to submitted request parameters.
        /// </summary>
        [Function(nameof(SubmitDataRefreshRequestManual))]
        public async Task<IActionResult> SubmitDataRefreshRequestManual(
            [HttpTrigger(AuthorizationLevel.Function, "post")]
            HttpRequest httpRequest)
        {
            try
            {
                var request = await ReadRequestBody<DataRefreshRequest>(httpRequest);
                var result = await dataRefreshRequester.RequestDataRefresh(request, true);
                return new JsonResult(result);
            }
            catch (Exception ex)
            {
                return new BadRequestObjectResult(ex);
            }
        }

        /// <summary>
        /// Requests a full data refresh, if necessary.
        /// </summary>
        [SuppressMessage(null, SuppressMessage.UnusedParameter, Justification = SuppressMessage.UsedByAzureTrigger)]
        [Function(nameof(SubmitDataRefreshRequest))]
        public async Task SubmitDataRefreshRequest([TimerTrigger("%DataRefresh:CronTab%")] TimerInfo timerInfo)
        {
            var request = new DataRefreshRequest { ForceDataRefresh = false };
            await dataRefreshRequester.RequestDataRefresh(request, false);
        }

        /// <summary>
        /// Re-requests every data refresh that has stalled, i.e. that is still open but that nothing is working on.
        /// Such a record blocks all subsequent refreshes until it is completed; the watchdog re-requests it automatically.
        /// </summary>
        [Function(nameof(RecoverStalledDataRefreshes))]
        public async Task RecoverStalledDataRefreshes(
            [TimerTrigger("%DataRefresh:WatchdogCronSchedule%")] TimerInfo _)
        {
            await dataRefreshWatchdog.RecoverStalledRefreshes();
        }

        [Function(nameof(RunDataRefresh))]
        public async Task RunDataRefresh(
            [ServiceBusTrigger(
                "%DataRefresh:RequestsTopic%",
                "%DataRefresh:RequestsTopicSubscription%",
                Connection = "MessagingServiceBus:ConnectionString")]
            ValidatedDataRefreshRequest request,
            CancellationToken cancellationToken)
        {
            // Logged before anything else can fail, and before any guard runs, so that every delivery leaves a trace -
            // including the duplicates the lease turns away. Concurrent invocations of the same record are otherwise
            // indistinguishable in telemetry; this id is also what the lease is taken under, so the log line and the
            // record's LeaseOwner column can be read together to establish whether invocations really did overlap.
            var invocationId = Guid.NewGuid();
            logger.SendTrace(
                $"DATA REFRESH: Invocation {invocationId} received a request to run data refresh record {request.DataRefreshRecordId}.");

            // The token is signalled when the host is about to stop this invocation, for example on a restart of the app.
            await dataRefreshOrchestrator.OrchestrateDataRefresh(request.DataRefreshRecordId, invocationId, cancellationToken);
        }

        [SuppressMessage(null, SuppressMessage.UnusedParameter, Justification = SuppressMessage.UsedByAzureTrigger)]
        [Function(nameof(RunDataRefreshCleanupAfterJobRequestDeadLetters))]
        public async Task RunDataRefreshCleanupAfterJobRequestDeadLetters(
            [ServiceBusTrigger(
                "%DataRefresh:RequestsTopic%/Subscriptions/%DataRefresh:RequestsTopicSubscription%/$DeadLetterQueue",
                "%DataRefresh:RequestsTopicSubscription%",
                Connection = "MessagingServiceBus:ConnectionString")]
            ValidatedDataRefreshRequest request)
        {
            await dataRefreshCleanupService.RunDataRefreshCleanup();
        }

        /// <summary>
        /// Manually triggers cleanup after the data refresh.
        /// This clean up covers scaling down the database that was scaled up for the refresh, and re-enabling donor update functions.
        /// Clean up should have been run if the job completed, whether successfully or not.
        /// The only time this should be triggered is if the server running the data refresh was restarted while the job was in progress, causing it to skip tear-down.
        /// </summary>
        [SuppressMessage(null, SuppressMessage.UnusedParameter, Justification = SuppressMessage.UsedByAzureTrigger)]
        [Function(nameof(RunDataRefreshCleanup))]
        public async Task RunDataRefreshCleanup([HttpTrigger(AuthorizationLevel.Function, "post")] HttpRequest httpRequest)
        {
            await dataRefreshCleanupService.RunDataRefreshCleanup();
        }

        /// <summary>
        /// Takes a manual decision for a data refresh that is paused, because more donors failed in the donor genotype
        /// precomputation stage than the threshold allows: Complete, RetryFailedBatches or Fail. See README_Support.md.
        /// </summary>
        /// <returns>
        /// 200 when the decision is taken; 400 for a body that is not valid; 404 for an unknown record; 409 when the record is
        /// not paused, is closed, or has a decision already; 500 when the decision is recorded but the refresh request was not
        /// published.
        /// </returns>
        [Function(ResolvePausedDataRefreshRequest.EndpointName)]
        public async Task<IActionResult> ResolvePausedDataRefresh([HttpTrigger(AuthorizationLevel.Function, "post")] HttpRequest httpRequest)
        {
            ResolvePausedDataRefreshRequest request;
            try
            {
                request = await ReadRequestBody<ResolvePausedDataRefreshRequest>(httpRequest);
            }
            catch (JsonException e)
            {
                return new BadRequestObjectResult($"The body is not valid: {e.Message}");
            }

            var resolution = await pausedDataRefreshResolver.Resolve(request);
            var statusCode = resolution.Outcome switch
            {
                PausedDataRefreshResolutionOutcome.Accepted => StatusCodes.Status200OK,
                PausedDataRefreshResolutionOutcome.InvalidRequest => StatusCodes.Status400BadRequest,
                PausedDataRefreshResolutionOutcome.NotFound => StatusCodes.Status404NotFound,
                PausedDataRefreshResolutionOutcome.Conflict => StatusCodes.Status409Conflict,
                PausedDataRefreshResolutionOutcome.NotPublished => StatusCodes.Status500InternalServerError,
                _ => throw new ArgumentOutOfRangeException(nameof(resolution.Outcome), resolution.Outcome, null)
            };

            return new JsonResult(new
            {
                Outcome = resolution.Outcome.ToString(),
                resolution.Message,
                resolution.DataRefreshRecordId,
                Decision = resolution.Decision?.ToString()
            }) { StatusCode = statusCode };
        }

        private static async Task<T> ReadRequestBody<T>(HttpRequest request)
        {
            return JsonConvert.DeserializeObject<T>(await new StreamReader(request.Body).ReadToEndAsync());
        }
    }
}
