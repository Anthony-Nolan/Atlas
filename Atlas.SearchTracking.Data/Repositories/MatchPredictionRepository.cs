using Atlas.SearchTracking.Common.Enums;
using Atlas.SearchTracking.Common.Models;
using Atlas.SearchTracking.Data.Context;
using Atlas.SearchTracking.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace Atlas.SearchTracking.Data.Repositories
{
    public interface IMatchPredictionRepository
    {
        Task TrackStartedEvent(MatchPredictionStartedEvent matchPredictionStartedEvent);

        /// <summary>
        /// Saves the completion on the match prediction row of the search.
        /// </summary>
        /// <returns>
        /// False, and nothing is saved, when the search has no match prediction row. This happens when the <c>MatchPredictionStarted</c>
        /// event was never sent, for example because its activity failed. Search Tracking gets the events of a search in order (one
        /// session per search), so the row does not come later, and a retry would not help.
        /// </returns>
        Task<bool> TrackCompletedEvent(MatchPredictionCompletedEvent matchPredictionCompletedEvent);

        Task TrackTimingEvent(MatchPredictionTimingEvent matchPredictionTimingEvent, SearchTrackingEventType eventType);

        Task<SearchRequestMatchPrediction> GetSearchRequestMatchPredictionById(int id);
    }

    public class MatchPredictionRepository : IMatchPredictionRepository
    {
        private readonly ISearchTrackingContext context;

        private DbSet<SearchRequestMatchPrediction> MatchPredictionTimings => context.SearchRequestMatchPredictions;
        private DbSet<SearchRequest> SearchRequests => context.SearchRequests;

        public MatchPredictionRepository(ISearchTrackingContext context)
        {
            this.context = context;
        }

        public async Task TrackStartedEvent(MatchPredictionStartedEvent matchPredictionStartedEvent)
        {
            var id = await GetSearchRequestIdByIdentifier(matchPredictionStartedEvent.SearchIdentifier);

            var matchPrediction = new SearchRequestMatchPrediction
            {
                SearchRequestId = id,
                InitiationTimeUtc = matchPredictionStartedEvent.InitiationTimeUtc,
                StartTimeUtc = matchPredictionStartedEvent.StartTimeUtc,
                IsParallelMatchPrediction = matchPredictionStartedEvent.IsParallelMatchPrediction,
                IsPrecomputedMatchPrediction = matchPredictionStartedEvent.IsPrecomputedMatchPrediction
            };

            MatchPredictionTimings.Add(matchPrediction);
            await context.SaveChangesAsync();
        }

        public async Task<bool> TrackCompletedEvent(MatchPredictionCompletedEvent matchPredictionCompletedEvent)
        {
            var id = await GetSearchRequestIdByIdentifier(matchPredictionCompletedEvent.SearchIdentifier);

            var matchPrediction = await MatchPredictionTimings.FirstOrDefaultAsync(x => x.SearchRequestId == id);
            if (matchPrediction == null)
            {
                return false;
            }

            var completionDetails = matchPredictionCompletedEvent.CompletionDetails;

            matchPrediction.CompletionTimeUtc = matchPredictionCompletedEvent.CompletionTimeUtc;
            matchPrediction.IsSuccessful = completionDetails.IsSuccessful;
            matchPrediction.FailureInfo_Message = completionDetails.FailureInfo?.Message;
            matchPrediction.FailureInfo_ExceptionStacktrace = completionDetails.FailureInfo?.ExceptionStacktrace;
            matchPrediction.FailureInfo_Type = completionDetails.FailureInfo?.Type;
            matchPrediction.FailureInfo_Stage = completionDetails.FailureInfo?.Stage;
            await context.SaveChangesAsync();
            return true;
        }

        public async Task TrackTimingEvent(MatchPredictionTimingEvent matchPredictionTimingEvent, SearchTrackingEventType eventType)
        {
            var id = await GetSearchRequestIdByIdentifier(matchPredictionTimingEvent.SearchIdentifier);

            var matchPrediction = await GetRequiredMatchPredictionTiming(id);
            var timingProperty = SearchTrackingConstants.MatchPredictionColumnMappings[eventType];

            matchPrediction.GetType().GetProperty(timingProperty)?.SetValue(matchPrediction, matchPredictionTimingEvent.TimeUtc);
            await context.SaveChangesAsync();
        }

        public async Task<SearchRequestMatchPrediction> GetSearchRequestMatchPredictionById(int id)
        {
            var matchPrediction = await MatchPredictionTimings
                .FirstOrDefaultAsync(x => x.SearchRequestId == id);

            if (matchPrediction == null)
            {
                throw new Exception($"Match prediction timing for search id { id } not found");
            }

            return matchPrediction;
        }

        private async Task<SearchRequestMatchPrediction> GetRequiredMatchPredictionTiming(int searchRequestId)
        {
            var matchPrediction = await MatchPredictionTimings
                .FirstOrDefaultAsync(x => x.SearchRequestId == searchRequestId);

            if (matchPrediction == null)
            {
                throw new Exception($"Match prediction timing for search id { searchRequestId } not found");
            }

            return matchPrediction;
        }

        private async Task<int> GetSearchRequestIdByIdentifier(Guid searchIdentifier)
        {
            var searchRequest = await SearchRequests.FirstOrDefaultAsync(x => x.SearchIdentifier == searchIdentifier);

            if (searchRequest == null)
            {
                throw new Exception($"Search request with identifier {searchIdentifier} not found");
            }

            return searchRequest.Id;
        }
    }
}
