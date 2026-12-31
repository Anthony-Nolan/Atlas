using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Client.Models.Search.Results.Matching;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.ApplicationInsights.Timing;
using Atlas.Common.ServiceBus;
using Atlas.Functions.Models;
using Atlas.Functions.Services;
using Atlas.Functions.Services.BlobStorageClients;
using Atlas.Functions.Settings;
using Atlas.SearchTracking.Common.Dispatchers;
using Atlas.MatchPrediction.Data.Repositories;
using Atlas.MatchPrediction.ExternalInterface.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Options;

namespace Atlas.Functions.DurableFunctions.Search.Activity
{
    public class SearchActivityFunctions
    {
        private readonly IMatchPredictionInputBuilder matchPredictionInputBuilder;
        private readonly ISearchCompletionMessageSender searchCompletionMessageSender;
        private readonly IMatchingResultsDownloader matchingResultsDownloader;
        private readonly IAtlasLogger logger;
        private readonly IMatchPredictionRequestBlobClient matchPredictionRequestBlobClient;
        private readonly SearchLoggingContext loggingContext;
        private readonly IMatchPredictionSearchTrackingDispatcher matchPredictionSearchTrackingDispatcher;

        private readonly IMessageBatchPublisher<ParallelMatchPredictionBatchRequest> parallelBatchPublisher;
        private readonly IParallelMatchPredictionRepository parallelMatchPredictionRepository;
        private readonly int parallelMatchPredictionBatchSize;

        public SearchActivityFunctions(
            IMatchPredictionInputBuilder matchPredictionInputBuilder,
            ISearchCompletionMessageSender searchCompletionMessageSender,
            IMatchingResultsDownloader matchingResultsDownloader,
            ISearchLogger<SearchLoggingContext> logger,
            IMatchPredictionRequestBlobClient matchPredictionRequestBlobClient,
            IMatchPredictionSearchTrackingDispatcher matchPredictionSearchTrackingDispatcher,
            IMessageBatchPublisher<ParallelMatchPredictionBatchRequest> parallelBatchPublisher,
            IParallelMatchPredictionRepository parallelMatchPredictionRepository,
            IOptions<OrchestrationSettings> orchestrationSettings,
            SearchLoggingContext loggingContext)
        {
            this.matchPredictionInputBuilder = matchPredictionInputBuilder;
            this.searchCompletionMessageSender = searchCompletionMessageSender;
            this.matchingResultsDownloader = matchingResultsDownloader;
            this.logger = logger;
            this.matchPredictionRequestBlobClient = matchPredictionRequestBlobClient;
            this.matchPredictionSearchTrackingDispatcher = matchPredictionSearchTrackingDispatcher;
            this.parallelBatchPublisher = parallelBatchPublisher;
            this.parallelMatchPredictionRepository = parallelMatchPredictionRepository;
            this.loggingContext = loggingContext;
            parallelMatchPredictionBatchSize = orchestrationSettings.Value.ParallelMatchPredictionBatchSize;
        }

        /// <summary>
        /// Downloads matching results, builds batched inputs using
        /// <see cref="OrchestrationSettings.ParallelMatchPredictionBatchSize"/>, uploads blobs, then creates the run
        /// record and pre-creates one batch row per blob (<c>BatchSequenceNumber</c> 0 … N−1 matching the order in
        /// <c>blobLocations</c>), and finally publishes one <see cref="ParallelMatchPredictionBatchRequest"/> message
        /// per blob to <c>parallel-match-prediction-requests</c>. The ACA Worker processes each batch and publishes
        /// results to <c>parallel-match-prediction-results</c>; the aggregator handles final persistence. If publishing
        /// fails the run is recorded as a dispatch failure and the exception swallowed — see
        /// <see cref="IParallelMatchPredictionRepository.MarkRunAsDispatchFailed"/>.
        /// </summary>
        [Function(nameof(PrepareAndDispatchParallelMatchPredictionBatches))]
        public async Task PrepareAndDispatchParallelMatchPredictionBatches(
            [ActivityTrigger] PrepareAndDispatchParallelMatchPredictionBatchesParameters parameters)
        {
            var matchingResultsNotification = parameters.MatchingResultsNotification;
            InitializeLoggingContext(matchingResultsNotification.SearchRequestId);

            var trackingSearchIdentifier = matchingResultsNotification.IsRepeatSearch
                ? new Guid(matchingResultsNotification.RepeatSearchRequestId)
                : new Guid(matchingResultsNotification.SearchRequestId);
            var originalSearchIdentifier = matchingResultsNotification.IsRepeatSearch
                ? new Guid(matchingResultsNotification.SearchRequestId)
                : (Guid?)null;

            await matchPredictionSearchTrackingDispatcher.ProcessPrepareBatchesStarted(trackingSearchIdentifier, originalSearchIdentifier);

            var matchingResults = await logger.RunTimedAsync("Download matching results", async () =>
                await matchingResultsDownloader.Download(
                    matchingResultsNotification.ResultsFileName,
                    matchingResultsNotification.IsRepeatSearch,
                    matchingResultsNotification.ResultsBatched ? matchingResultsNotification.BatchFolderName : null)
            );

            var matchPredictionInputs = await logger.RunTimedAsync("Build Parallel Match Prediction Inputs", async () =>
                await matchPredictionInputBuilder.BuildMatchPredictionInputs(matchingResults, parallelMatchPredictionBatchSize)
            );

            IList<string> blobLocations;
            using (logger.RunTimed("Uploading parallel match prediction requests"))
            {
                var fileNames = await matchPredictionRequestBlobClient.UploadMatchProbabilityRequests(
                    matchingResultsNotification.SearchRequestId, matchPredictionInputs);
                blobLocations = fileNames.ToList();
            }

            await matchPredictionSearchTrackingDispatcher.ProcessPrepareBatchesEnded(trackingSearchIdentifier, originalSearchIdentifier);

            var runCreationResult = await parallelMatchPredictionRepository.CreateRun(
                new CreateParallelMatchPredictionRunInfo(
                    SearchIdentifier: new Guid(matchingResultsNotification.SearchRequestId),
                    IsRepeatSearch: matchingResultsNotification.IsRepeatSearch,
                    RepeatSearchIdentifier: matchingResultsNotification.RepeatSearchRequestId != null
                        ? new Guid(matchingResultsNotification.RepeatSearchRequestId)
                        : null,
                    ResultsFileName: matchingResultsNotification.ResultsFileName,
                    ResultsBatched: matchingResultsNotification.ResultsBatched,
                    BatchFolderName: matchingResultsNotification.BatchFolderName,
                    MatchingAlgorithmElapsedTime: matchingResultsNotification.ElapsedTime,
                    SearchInitiatedTimeUtc: parameters.SearchInitiatedTimeUtc,
                    TotalBatchCount: blobLocations.Count
                )
            );

            // Materialised before the try so request-construction bugs (e.g. a BatchIdsBySequence index mismatch)
            // propagate as real failures instead of being swallowed by the dispatch-failure catch below.
            var batchRequests = blobLocations.Select((location, index) => new ParallelMatchPredictionBatchRequest
            {
                BlobLocation = location,
                SearchRequestId = matchingResultsNotification.SearchRequestId,
                IsRepeatSearch = matchingResultsNotification.IsRepeatSearch,
                RepeatSearchRequestId = matchingResultsNotification.IsRepeatSearch
                    ? matchingResultsNotification.RepeatSearchRequestId
                    : null,
                ParallelRunId = runCreationResult.RunId,
                BatchId = runCreationResult.BatchIdsBySequence[index],
                BatchSequenceNumber = index,
            }).ToList();

            try
            {
                await parallelBatchPublisher.BatchPublish(batchRequests);
            }
            catch (Exception e)
            {
                logger.SendException(e, LogLevel.Error, new Dictionary<string, string>
                {
                    { "Stage", nameof(PrepareAndDispatchParallelMatchPredictionBatches) },
                    { "SearchRequestId", matchingResultsNotification.SearchRequestId },
                    { "ParallelRunId", runCreationResult.RunId.ToString() },
                });

                await parallelMatchPredictionRepository.MarkRunAsDispatchFailed(
                    runCreationResult.RunId,
                    $"Failed to dispatch parallel match prediction batch requests to Service Bus: {e.Message}",
                    e.ToString(),
                    DateTime.UtcNow);

                // Exception is not rethrown in order for Durable Function to complete "successfully" and let the finaliser process the now failed run.
                // All the necessary failure processing is performed there.
            }
        }

        [Function(nameof(SendFailureNotification))]
        public async Task SendFailureNotification([ActivityTrigger] SendFailureNotificationParameters parameters)
        {
            InitializeLoggingContext(parameters.SearchRequestId);
            var trackingSearchIdentifier = new Guid(parameters.RepeatSearchRequestId ?? parameters.SearchRequestId);
            var originalSearchIdentifier = parameters.RepeatSearchRequestId != null
                ? new Guid(parameters.SearchRequestId)
                : (Guid?)null;
            await searchCompletionMessageSender.PublishFailureMessage(parameters);
            await matchPredictionSearchTrackingDispatcher.ProcessResultsSent(trackingSearchIdentifier, originalSearchIdentifier);
        }

        [Function(nameof(SendMatchPredictionProcessInitiated))]
        public async Task SendMatchPredictionProcessInitiated([ActivityTrigger] MatchPredictionProcessInitiatedParameters parameters)
        {
            await matchPredictionSearchTrackingDispatcher.ProcessInitiation(
                parameters.SearchIdentifier, parameters.OriginalSearchIdentifier, parameters.InitiationTimeUtc, parameters.IsPrecomputedMatchPrediction);
        }

        [Function(nameof(SendMatchPredictionProcessCompleted))]
        public async Task SendMatchPredictionProcessCompleted([ActivityTrigger] MatchPredictionProcessCompletedParameters parameters)
        {
            await matchPredictionSearchTrackingDispatcher.ProcessCompleted(
                (parameters.SearchIdentifier,
                    parameters.OriginalSearchIdentifier,
                    parameters.IsSuccessful,
                    parameters.FailureInfo,
                    parameters.DonorsPerBatch,
                    parameters.TotalNumberOfBatches)
                );
        }

        private void InitializeLoggingContext(string searchRequestId)
        {
            loggingContext.SearchRequestId = searchRequestId;
        }
    }
}