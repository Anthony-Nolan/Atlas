namespace Atlas.Utilities.RerunFailedSearches
{
    /// <summary>
    /// One-time utility (ATL-158) that finds searches which failed after a given date and re-submits them
    /// directly onto the matching request topics with a configurable <c>ParallelMatchPrediction</c> value.
    /// Runs first-time searches and repeat searches as two independent passes. A repeat search that has already changed the
    /// stored result set of its original search is not sent again: its matching results notification is sent again instead
    /// (ATL-612).
    /// </summary>
    public class RerunFailedSearchesRunner
    {
        private readonly IFailedSearchNotificationReader notificationReader;
        private readonly IFailedSearchTrackingReader trackingReader;
        private readonly IFailedSearchResubmitter resubmitter;
        private readonly IRepeatSearchHistoryReader historyReader;
        private readonly IMatchingResultsNotificationReader matchingNotificationReader;
        private readonly RerunSettings settings;
        private readonly TextWriter output;

        public RerunFailedSearchesRunner(
            IFailedSearchNotificationReader notificationReader,
            IFailedSearchTrackingReader trackingReader,
            IFailedSearchResubmitter resubmitter,
            IRepeatSearchHistoryReader historyReader,
            IMatchingResultsNotificationReader matchingNotificationReader,
            RerunSettings settings,
            TextWriter output)
        {
            this.notificationReader = notificationReader;
            this.trackingReader = trackingReader;
            this.resubmitter = resubmitter;
            this.historyReader = historyReader;
            this.matchingNotificationReader = matchingNotificationReader;
            this.settings = settings;
            this.output = output;
        }

        public async Task Run(RerunInputs inputs)
        {
            output.WriteLine(
                $"Rerun failed searches — from {inputs.FromDateUtc:o}; " +
                $"onlyParallelFailures={inputs.OnlyReplayMatchPredictionParallelFailures}; " +
                $"forcedParallel={inputs.ForcedParallelMatchPredictionInRequest}");

            await RunSearches(inputs);
            await RunRepeatSearches(inputs);
        }

        private async Task RunSearches(RerunInputs inputs)
        {
            var failed = await notificationReader.GetFailedSince(
                settings.SearchResultsTopic, settings.ResultsAuditSubscription, inputs.FromDateUtc);
            output.WriteLine($"[Searches] Failed notifications since {inputs.FromDateUtc:o}: {failed.Count}");

            var identifiers = ParseDistinctGuids(failed.Select(f => f.SearchRequestId));
            var tracked = await trackingReader.GetSearches(identifiers, inputs.OnlyReplayMatchPredictionParallelFailures);
            output.WriteLine($"[Searches] Matching tracked searches to re-run: {tracked.Count}");

            foreach (var search in tracked)
            {
                try
                {
                    output.WriteLine($"[Searches] re-submitting {search.SearchIdentifier}");
                    await resubmitter.ResubmitSearch(
                        search.SearchIdentifier.ToString(), search.RequestJson, inputs.ForcedParallelMatchPredictionInRequest);
                }
                catch (Exception ex)
                {
                    output.WriteLine($"[Searches] FAILED to re-submit {search.SearchIdentifier}: {ex.Message}");
                }
            }
        }

        private async Task RunRepeatSearches(RerunInputs inputs)
        {
            var failed = await notificationReader.GetFailedSince(
                settings.RepeatSearchResultsTopic, settings.ResultsAuditSubscription, inputs.FromDateUtc);
            output.WriteLine($"[RepeatSearches] Failed notifications since {inputs.FromDateUtc:o}: {failed.Count}");

            // For a repeat search: SearchIdentifier == notification.RepeatSearchRequestId,
            // OriginalSearchIdentifier == notification.SearchRequestId.
            var identifiers = failed
                .Select(f => (Repeat: f.RepeatSearchRequestId, Original: f.SearchRequestId))
                .Where(pair => Guid.TryParse(pair.Repeat, out _) && Guid.TryParse(pair.Original, out _))
                .Select(pair => new RepeatSearchIdentifiers(Guid.Parse(pair.Repeat!), Guid.Parse(pair.Original)))
                .Distinct()
                .ToList();

            var tracked = await trackingReader.GetRepeatSearches(identifiers, inputs.OnlyReplayMatchPredictionParallelFailures);
            output.WriteLine($"[RepeatSearches] Matching tracked repeat searches to re-run: {tracked.Count}");

            if (tracked.Count == 0)
            {
                return;
            }

            // A repeat search with a history row has already changed the stored result set of its original search. Its request
            // must not be sent again: the repeat search would send no results. Only its match prediction is run again.
            var recordedIds = await historyReader.GetRecordedRepeatSearchIds(
                tracked.Select(s => s.SearchIdentifier.ToString()).Distinct().ToList());
            output.WriteLine($"[RepeatSearches] Of these, already recorded in the repeat search history: {recordedIds.Count}");

            var notifications = recordedIds.Count == 0
                ? new Dictionary<string, MatchingResultsNotificationMessage>()
                : await matchingNotificationReader.GetSuccessfulRepeatSearchNotifications(
                    settings.RepeatSearchMatchingResultsTopic, settings.ResultsAuditSubscription, recordedIds.ToList());

            int requestsSent = 0, notificationsSent = 0, skipped = 0, failedCount = 0;

            foreach (var search in tracked)
            {
                var repeatSearchId = search.SearchIdentifier.ToString();
                var originalSearchId = search.OriginalSearchIdentifier!.Value.ToString();
                var label = $"repeat {repeatSearchId} (original {originalSearchId})";

                try
                {
                    if (!recordedIds.Contains(repeatSearchId))
                    {
                        output.WriteLine($"[RepeatSearches] re-submitting {label}: request sent again");
                        await resubmitter.ResubmitRepeatSearch(
                            repeatSearchId, originalSearchId, search.RequestJson, inputs.ForcedParallelMatchPredictionInRequest);
                        requestsSent++;
                    }
                    else if (notifications.TryGetValue(repeatSearchId, out var notification))
                    {
                        output.WriteLine(
                            $"[RepeatSearches] {label} has already changed its stored result set: matching results notification " +
                            $"(sent {notification.EnqueuedTimeUtc:o}) sent again to '{settings.RepeatSearchMatchingResultsTopic}', " +
                            "so only match prediction runs again");
                        await resubmitter.ResendRepeatSearchMatchingResultsNotification(
                            notification, inputs.ForcedParallelMatchPredictionInRequest);
                        notificationsSent++;
                    }
                    else
                    {
                        output.WriteLine(
                            $"[RepeatSearches] SKIPPED {label}: it has already changed its stored result set, so its request cannot be " +
                            $"sent again, and its matching results notification is no longer in the '{settings.ResultsAuditSubscription}' " +
                            $"subscription of '{settings.RepeatSearchMatchingResultsTopic}'. It cannot be rerun automatically: " +
                            "see README_Support, \"Rerunning a repeat search that failed after matching\".");
                        skipped++;
                    }
                }
                catch (Exception ex)
                {
                    output.WriteLine($"[RepeatSearches] FAILED to re-run {label}: {ex.Message}");
                    failedCount++;
                }
            }

            output.WriteLine(
                $"[RepeatSearches] Requests sent again: {requestsSent}; matching results notifications sent again: {notificationsSent}; " +
                $"skipped: {skipped}; failed: {failedCount}");
        }

        private static IReadOnlyCollection<Guid> ParseDistinctGuids(IEnumerable<string?> raw) =>
            raw.Where(id => Guid.TryParse(id, out _)).Select(id => Guid.Parse(id!)).Distinct().ToList();
    }
}
