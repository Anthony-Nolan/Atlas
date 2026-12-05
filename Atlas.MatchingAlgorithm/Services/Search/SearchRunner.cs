using Atlas.Client.Models.Search.Results.LogFile;
using Atlas.Client.Models.Search.Results.Matching;
using Atlas.Client.Models.Search.Results.Matching.ResultSet;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.AzureStorage.Blob;
using Atlas.HlaMetadataDictionary.ExternalInterface.Exceptions;
using Atlas.MatchingAlgorithm.ApplicationInsights.ContextAwareLogging;
using Atlas.MatchingAlgorithm.Clients.ServiceBus;
using Atlas.MatchingAlgorithm.Common.Models;
using Atlas.MatchingAlgorithm.Models;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders;
using Atlas.MatchingAlgorithm.Settings.Azure;
using Atlas.MatchingAlgorithm.Settings.ServiceBus;
using Atlas.MatchingAlgorithm.Validators.SearchRequest;
using Atlas.SearchTracking.Common.Enums;
using FluentValidation;
using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using MatchingAlgorithmFailureInfo = Atlas.SearchTracking.Common.Models.MatchingAlgorithmFailureInfo;

namespace Atlas.MatchingAlgorithm.Services.Search
{
    public interface ISearchRunner
    {
        /// <param name="identifiedSearchRequest"></param>
        /// <param name="attemptNumber">The number of times this <paramref name="identifiedSearchRequest"/> has been attempted, including the current attempt.</param>
        Task RunSearch(IdentifiedSearchRequest identifiedSearchRequest, int attemptNumber, DateTimeOffset enqueuedTimeUtc);
    }

    public class SearchRunner : ISearchRunner
    {
        private readonly ISearchServiceBusClient searchServiceBusClient;
        private readonly ISearchService searchService;
        private readonly ISearchResultsBlobStorageClient resultsBlobStorageClient;
        private readonly IAtlasLogger searchLogger;
        private readonly MatchingAlgorithmSearchLoggingContext searchLoggingContext;
        private readonly IActiveHlaNomenclatureVersionAccessor hlaNomenclatureVersionAccessor;
        private readonly IActiveDataRefreshRecordAccessor activeDataRefreshRecordAccessor;
        private readonly IMatchingFailureNotificationSender matchingFailureNotificationSender;
        private readonly int searchRequestMaxRetryCount;
        private readonly AzureStorageSettings azureStorageSettings;
        private readonly MatchingAlgorithmSearchTrackingContext matchingAlgorithmSearchTrackingContext;
        private readonly ISearchTrackingEventPublisher searchTrackingEventPublisher;

        public SearchRunner(
            ISearchServiceBusClient searchServiceBusClient,
            ISearchService searchService,
            ISearchResultsBlobStorageClient resultsBlobStorageClient,
            IMatchingAlgorithmSearchLogger searchLogger,
            MatchingAlgorithmSearchLoggingContext searchLoggingContext,
            IActiveHlaNomenclatureVersionAccessor hlaNomenclatureVersionAccessor,
            IActiveDataRefreshRecordAccessor activeDataRefreshRecordAccessor,
            MessagingServiceBusSettings messagingServiceBusSettings,
            IMatchingFailureNotificationSender matchingFailureNotificationSender,
            AzureStorageSettings azureStorageSettings,
            MatchingAlgorithmSearchTrackingContext matchingAlgorithmSearchTrackingContext,
            ISearchTrackingEventPublisher searchTrackingEventPublisher)
        {
            this.searchServiceBusClient = searchServiceBusClient;
            this.searchService = searchService;
            this.resultsBlobStorageClient = resultsBlobStorageClient;
            this.searchLogger = searchLogger;
            this.searchLoggingContext = searchLoggingContext;
            this.hlaNomenclatureVersionAccessor = hlaNomenclatureVersionAccessor;
            this.activeDataRefreshRecordAccessor = activeDataRefreshRecordAccessor;
            this.matchingFailureNotificationSender = matchingFailureNotificationSender;
            searchRequestMaxRetryCount = messagingServiceBusSettings.SearchRequestsMaxDeliveryCount;
            this.azureStorageSettings = azureStorageSettings;
            this.matchingAlgorithmSearchTrackingContext = matchingAlgorithmSearchTrackingContext;
            this.searchTrackingEventPublisher = searchTrackingEventPublisher;
        }

        public async Task RunSearch(IdentifiedSearchRequest identifiedSearchRequest, int attemptNumber, DateTimeOffset enqueuedTimeUtc)
        {
            var searchStartTime = DateTimeOffset.UtcNow;
            var searchRequestId = identifiedSearchRequest.Id;
            searchLoggingContext.SearchRequestId = searchRequestId;
            var hlaNomenclatureVersion = hlaNomenclatureVersionAccessor.GetActiveHlaNomenclatureVersion();
            // Comes from the same cached record as the version (and the database that matching reads), so match prediction can
            // later tell which transient database these results came from.
            var dataRefreshRecordId = activeDataRefreshRecordAccessor.GetActiveRecord()?.Id;
            searchLoggingContext.HlaNomenclatureVersion = hlaNomenclatureVersion;
            var requestCompletedSuccessfully = false;
            var searchStopWatch = new Stopwatch();
            DateTime? resultsSentTime = null;
            int? numberOfResults = null;
            MatchingAlgorithmFailureInfo matchingAlgorithmFailureInfo = null;

            matchingAlgorithmSearchTrackingContext.SearchIdentifier = new Guid(searchRequestId);
            matchingAlgorithmSearchTrackingContext.AttemptNumber = (byte)attemptNumber;

            var failureStage = MatchingAlgorithmFailureStage.Initiation;
            try
            {
                // Must run before validation: search tracking creates the attempt row on this event, and the completed event sent from
                // `finally` needs that row, else it is retried until dead-lettered.
                await searchTrackingEventPublisher.ProcessInitiation(enqueuedTimeUtc.UtcDateTime, searchStartTime.UtcDateTime);

                failureStage = MatchingAlgorithmFailureStage.Validation;
                await new SearchRequestValidator().ValidateAndThrowAsync(identifiedSearchRequest.SearchRequest);

                failureStage = MatchingAlgorithmFailureStage.AlgorithmCore;
                searchStopWatch.Start();
                var results = (await searchService.Search(identifiedSearchRequest.SearchRequest, null)).ToList();
                searchStopWatch.Stop();

                var searchResultSet = new OriginalMatchingAlgorithmResultSet
                {
                    SearchRequestId = searchRequestId,
                    Results = results,
                    TotalResults = results.Count,
                    MatchingAlgorithmHlaNomenclatureVersion = hlaNomenclatureVersion,
                    MatchingAlgorithmDataRefreshRecordId = dataRefreshRecordId,
                    BlobStorageContainerName = azureStorageSettings.SearchResultsBlobContainer,
                    SearchRequest = identifiedSearchRequest.SearchRequest,
                    BatchedResult = azureStorageSettings.ShouldBatchResults,
                    MatchingStartTime = searchStartTime
                };

                failureStage = MatchingAlgorithmFailureStage.PersistingResults;
                await searchTrackingEventPublisher.ProcessPersistingResultsStarted();
                await resultsBlobStorageClient.UploadResults(searchResultSet, azureStorageSettings.SearchResultsBatchSize,
                    searchResultSet.SearchRequestId);
                await searchTrackingEventPublisher.ProcessPersistingResultsEnded();
                numberOfResults = results.Count;

                failureStage = MatchingAlgorithmFailureStage.ResultsNotification;
                var notification = new MatchingResultsNotification
                {
                    SearchRequest = identifiedSearchRequest.SearchRequest,
                    SearchRequestId = searchRequestId,
                    MatchingAlgorithmServiceVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(),
                    MatchingAlgorithmHlaNomenclatureVersion = hlaNomenclatureVersion,
                    WasSuccessful = true,
                    NumberOfResults = results.Count,
                    BlobStorageContainerName = azureStorageSettings.SearchResultsBlobContainer,
                    ResultsFileName = searchResultSet.ResultsFileName,
                    ElapsedTime = searchStopWatch.Elapsed,
                    ResultsBatched = azureStorageSettings.ShouldBatchResults,
                    BatchFolderName = azureStorageSettings.ShouldBatchResults && results.Any() ? searchRequestId : null
                };
                await searchServiceBusClient.PublishToResultsNotificationTopic(notification);

                resultsSentTime = DateTime.UtcNow;

                requestCompletedSuccessfully = true;
            }

            // Validation error is treated as an "Expected error" pathway and will not be retried.
            // This means only a single failure notification will be sent out, and the request message will be completed and not dead-lettered
            catch (ValidationException validationException)
            {
                searchLogger.SendTrace(
                    $"Validation failed for search id: {searchRequestId}). Exception: {validationException}", LogLevel.Error);

                // Set before the failure notification: if the notification fails too, the completed event still has the failure.
                matchingAlgorithmFailureInfo = new MatchingAlgorithmFailureInfo
                {
                    Type = MatchingAlgorithmFailureType.ValidationError,
                    Stage = failureStage,
                    Message = validationException.Message,
                    ExceptionStacktrace = validationException.ToString()
                };

                await matchingFailureNotificationSender.SendFailureNotification(identifiedSearchRequest, attemptNumber, 0,
                    validationException.Message);
                resultsSentTime = DateTime.UtcNow;

                // Do not re-throw the validation exception to prevent the search being retried or dead-lettered
            }
            // Invalid HLA is treated as an "Expected error" pathway and will not be retried.
            // This means only a single failure notification will be sent out, and the request message will be completed and not dead-lettered.
            catch (HlaMetadataDictionaryException hmdException)
            {
                searchLogger.SendTrace($"Failed to lookup HLA for search with id {searchRequestId}. Exception: {hmdException}", LogLevel.Error);

                // Set before the failure notification: if the notification fails too, the completed event still has the failure.
                matchingAlgorithmFailureInfo = new MatchingAlgorithmFailureInfo
                {
                    Type = MatchingAlgorithmFailureType.HlaMetadataDictionaryError,
                    Stage = failureStage,
                    Message = hmdException.Message,
                    ExceptionStacktrace = hmdException.ToString()
                };

                await matchingFailureNotificationSender.SendFailureNotification(identifiedSearchRequest, attemptNumber, 0, hmdException.Message);
                resultsSentTime = DateTime.UtcNow;

                // Do not re-throw the HMD exception to prevent the search being retried or dead-lettered.
            }
            // "Unexpected" exceptions will be re-thrown to ensure that the request will be retried or dead-lettered, as appropriate.
            catch (Exception e)
            {
                searchLogger.SendTrace($"Failed to run search with id {searchRequestId}. Exception: {e}", LogLevel.Error);

                // Set before the failure notification: the results notification and the failure notification use the same topic, so
                // when one fails the other usually fails too, and the completed event must still have the failure.
                matchingAlgorithmFailureInfo = new MatchingAlgorithmFailureInfo
                {
                    Type = MatchingAlgorithmFailureType.UnexpectedError,
                    Stage = failureStage,
                    Message = e.Message,
                    ExceptionStacktrace = e.ToString()
                };

                await matchingFailureNotificationSender.SendFailureNotification(identifiedSearchRequest, attemptNumber,
                    searchRequestMaxRetryCount - attemptNumber);
                resultsSentTime = DateTime.UtcNow;

                throw;
            }
            finally
            {
                await UploadSearchLog(new MatchingSearchLog
                {
                    SearchRequestId = searchRequestId,
                    WasSuccessful = requestCompletedSuccessfully,
                    AttemptNumber = attemptNumber,
                    SearchRequest = identifiedSearchRequest.SearchRequest,
                    RequestPerformanceMetrics = new RequestPerformanceMetrics
                    {
                        InitiationTime = enqueuedTimeUtc,
                        StartTime = searchStartTime,
                        CompletionTime = DateTimeOffset.UtcNow,
                        AlgorithmCoreStepDuration = searchStopWatch.Elapsed
                    }
                });

                await searchTrackingEventPublisher.ProcessCompleted(
                    (
                        HlaNomenclatureVersion: hlaNomenclatureVersion,
                        ResultsSentTimeUtc: resultsSentTime,
                        NumberOfResults: numberOfResults,
                        FailureInfo: matchingAlgorithmFailureInfo,
                        RepeatSearchResultsDetails: null,
                        NumberOfMatching: null
                    )
                );
            }
        }

        public async Task UploadSearchLog(MatchingSearchLog searchLog)
        {
            try
            {
                await resultsBlobStorageClient.UploadResults(searchLog, azureStorageSettings.SearchResultsBlobContainer, $"{searchLog.SearchRequestId}-log.json");
            }
            catch
            {
                searchLogger.SendTrace($"Failed to write performance log file for search with id {searchLog.SearchRequestId}.", LogLevel.Error);
            }
        }
    }
}