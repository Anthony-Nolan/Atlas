using Atlas.SearchTracking.Data.Repositories;
using Newtonsoft.Json;
using Atlas.SearchTracking.Common.Enums;
using Atlas.SearchTracking.Common.Models;
using Microsoft.Extensions.Logging;

namespace Atlas.SearchTracking.Services
{
    public interface ISearchTrackingEventProcessor
    {
        public Task HandleEvent(string body, SearchTrackingEventType eventType);
    }

    public class SearchTrackingEventProcessor : ISearchTrackingEventProcessor
    {
        private readonly ISearchRequestRepository searchRequestRepository;
        private readonly IMatchPredictionRepository matchPredictionRepository;
        private readonly ISearchRequestMatchingAlgorithmAttemptsRepository searchRequestMatchingAlgorithmAttemptsRepository;
        private readonly ILogger<SearchTrackingEventProcessor> logger;

        public SearchTrackingEventProcessor(ISearchRequestRepository searchRequestRepository,
            IMatchPredictionRepository matchPredictionRepository,
            ISearchRequestMatchingAlgorithmAttemptsRepository searchRequestMatchingAlgorithmAttemptsRepository,
            ILogger<SearchTrackingEventProcessor> logger)
        {
            this.searchRequestRepository = searchRequestRepository;
            this.matchPredictionRepository = matchPredictionRepository;
            this.searchRequestMatchingAlgorithmAttemptsRepository = searchRequestMatchingAlgorithmAttemptsRepository;
            this.logger = logger;
        }

        public async Task HandleEvent(string body, SearchTrackingEventType eventType)
        {
           switch (eventType)
            {
                case SearchTrackingEventType.SearchRequested:
                    var searchRequestedEvent = JsonConvert.DeserializeObject<SearchRequestedEvent>(body);
                    await searchRequestRepository.TrackSearchRequestedEvent(searchRequestedEvent);
                    break;
                case SearchTrackingEventType.MatchingAlgorithmAttemptStarted:
                    var matchingAlgorithmAttemptStartedEvent = JsonConvert.DeserializeObject<MatchingAlgorithmAttemptStartedEvent>(body);
                    await searchRequestMatchingAlgorithmAttemptsRepository.TrackStartedEvent(matchingAlgorithmAttemptStartedEvent);
                    break;
                case SearchTrackingEventType.MatchingAlgorithmCoreMatchingEnded or
                    SearchTrackingEventType.MatchingAlgorithmCoreMatchingStarted or
                    SearchTrackingEventType.MatchingAlgorithmCoreScoringEnded or
                    SearchTrackingEventType.MatchingAlgorithmCoreScoringStarted or
                    SearchTrackingEventType.MatchingAlgorithmPersistingResultsEnded or
                    SearchTrackingEventType.MatchingAlgorithmPersistingResultsStarted:
                    var matchingAlgorithmTimingEvent = JsonConvert.DeserializeObject<MatchingAlgorithmAttemptTimingEvent>(body);
                    await searchRequestMatchingAlgorithmAttemptsRepository.TrackTimingEvent(matchingAlgorithmTimingEvent, eventType);
                    break;
                case
                    SearchTrackingEventType.MatchingAlgorithmCompleted:
                    var matchingAlgorithmCompletedEvent = JsonConvert.DeserializeObject<MatchingAlgorithmCompletedEvent>(body);
                    await searchRequestRepository.TrackMatchingAlgorithmCompletedEvent(matchingAlgorithmCompletedEvent);
                    await searchRequestMatchingAlgorithmAttemptsRepository.TrackCompletedEvent(matchingAlgorithmCompletedEvent);
                    break;
                case SearchTrackingEventType.MatchPredictionStarted:
                    var matchPredictionStartedEvent = JsonConvert.DeserializeObject<MatchPredictionStartedEvent>(body);
                    await matchPredictionRepository.TrackStartedEvent(matchPredictionStartedEvent);
                    break;
                case SearchTrackingEventType.MatchPredictionBatchPreparationEnded or
                    SearchTrackingEventType.MatchPredictionBatchPreparationStarted or
                    SearchTrackingEventType.MatchPredictionRunningBatchesEnded or
                    SearchTrackingEventType.MatchPredictionRunningBatchesStarted or
                    SearchTrackingEventType.MatchPredictionPersistingResultsEnded or
                    SearchTrackingEventType.MatchPredictionPersistingResultsStarted:
                    var matchPredictionTimingEvent = JsonConvert.DeserializeObject<MatchPredictionTimingEvent>(body);
                    await matchPredictionRepository.TrackTimingEvent(matchPredictionTimingEvent, eventType);
                    break;
                case
                    SearchTrackingEventType.MatchPredictionCompleted:
                    var matchPredictionCompletedEvent = JsonConvert.DeserializeObject<MatchPredictionCompletedEvent>(body);
                    await searchRequestRepository.TrackMatchPredictionCompletedEvent(matchPredictionCompletedEvent);
                    if (!await matchPredictionRepository.TrackCompletedEvent(matchPredictionCompletedEvent))
                    {
                        // MatchPredictionStarted was never saved, for example because its activity failed. The SearchRequests columns
                        // have the result and the failure stage, so the event is not retried until it is dead-lettered.
                        logger.LogWarning(
                            "Search {SearchIdentifier} has no match prediction row, so the {EventType} event was saved only on the search request. " +
                            "IsSuccessful: {IsSuccessful}, failure stage: {FailureStage}.",
                            matchPredictionCompletedEvent.SearchIdentifier,
                            eventType,
                            matchPredictionCompletedEvent.CompletionDetails.IsSuccessful,
                            matchPredictionCompletedEvent.CompletionDetails.FailureInfo?.Stage);
                    }
                    break;
                case SearchTrackingEventType.MatchPredictionResultsSent:
                    var matchPredictionResultsSentEvent = JsonConvert.DeserializeObject<MatchPredictionResultsSentEvent>(body);
                    await searchRequestRepository.TrackMatchPredictionResultsSentEvent(matchPredictionResultsSentEvent);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(eventType));
            }
        }
    }
}
