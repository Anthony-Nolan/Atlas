using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Client.Models.Search.Results.Matching;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.AzureStorage.Blob;
using Atlas.RepeatSearch.Data.Models;
using Atlas.RepeatSearch.Data.Repositories;
using Atlas.RepeatSearch.Data.Settings;
using Atlas.RepeatSearch.Services.Search;

namespace Atlas.RepeatSearch.Services.ResultSetTracking
{
    public interface IOriginalSearchResultSetTracker
    {
        Task StoreOriginalSearchResults(MatchingResultsNotification notification);

        /// <summary>
        /// In one transaction: applies the diff of a repeat search to the canonical result set of its original search, and writes the
        /// history record of the repeat search. Changes nothing if the repeat search already has a history record.
        /// </summary>
        /// <returns>False if the repeat search already had a history record, so nothing was changed.</returns>
        Task<bool> ApplySearchResultDiff(RepeatSearchHistoryRecord historyRecord, SearchResultDifferential searchResultDifferential);
    }

    /// <summary>
    /// Only the donor code of a matching result. Json.NET skips the other properties, so the scoring data and the donor HLA
    /// of a results file are never held in memory.
    /// </summary>
    internal class DonorCodeOnlyResult
    {
        public string DonorCode { get; set; }
    }

    internal class OriginalSearchResultSetTracker : IOriginalSearchResultSetTracker
    {
        /// <summary>
        /// Kept out of sampling by <see cref="RepeatSearchEventsTelemetryInitializer"/>.
        /// </summary>
        internal const string StoredEventName = "Original search results stored";

        private readonly IBlobDownloader blobDownloader;
        private readonly ICanonicalResultSetRepository canonicalResultSetRepository;
        private readonly IAtlasLogger logger;
        private readonly int chunkSize;

        public OriginalSearchResultSetTracker(
            IBlobDownloader blobDownloader,
            ICanonicalResultSetRepository canonicalResultSetRepository,
            StoreOriginalSearchResultsBulkCopySettings settings,
            IAtlasLogger logger)
        {
            this.blobDownloader = blobDownloader;
            this.canonicalResultSetRepository = canonicalResultSetRepository;
            this.logger = logger;
            // Without the setting, all codes go in one chunk, as before chunks were added.
            chunkSize = settings.ChunkSize > 0 ? settings.ChunkSize : int.MaxValue;
        }

        public async Task StoreOriginalSearchResults(MatchingResultsNotification notification)
        {
            var searchRequestId = notification.SearchRequestId;
            var storeProperties = new Dictionary<string, string>
            {
                {"SearchRequestId", searchRequestId},
                {"NumberOfResults", notification.NumberOfResults?.ToString(CultureInfo.InvariantCulture)},
                {"ResultsBatched", notification.ResultsBatched.ToString()}
            };

            // SearchRequestTelemetryInitializer adds the search id to all telemetry of this store, for example its SQL dependencies.
            SearchRequestContext.SearchRequestId = searchRequestId;
            logger.SendTrace($"Storing the original search results of search {searchRequestId}.", LogLevel.Info, storeProperties);

            try
            {
                await StoreResultSet(notification);
            }
            catch (Exception exception)
            {
                // The host logs the failure of the function outside this async flow, so without the search id. This log has it, and
                // the size of the search, for example for a SQL timeout or a lost claim.
                logger.SendException(exception, LogLevel.Error, storeProperties);
                throw;
            }
        }

        private async Task StoreResultSet(MatchingResultsNotification notification)
        {
            var stopwatch = Stopwatch.StartNew();
            var searchRequestId = notification.SearchRequestId;

            var claim = await canonicalResultSetRepository.StartStoringResultSet(searchRequestId);
            if (claim == null)
            {
                await HandleStoreWithoutClaim(searchRequestId);
                return;
            }

            var donorCount = 0;
            var chunkCount = 0;

            if (notification.NumberOfResults > 0)
            {
                var chunk = new List<string>();
                await foreach (var donorCode in ReadDonorCodes(notification))
                {
                    chunk.Add(donorCode);
                    if (chunk.Count == chunkSize)
                    {
                        await AddChunk();
                    }
                }

                if (chunk.Count > 0)
                {
                    await AddChunk();
                }

                async Task AddChunk()
                {
                    await canonicalResultSetRepository.AddResultsChunk(claim, chunk);
                    donorCount += chunk.Count;
                    chunkCount++;
                    chunk = new List<string>();
                }
            }

            // A short set would make repeat searches report donors of the original search as new, so it is never marked complete.
            if (donorCount != (notification.NumberOfResults ?? 0))
            {
                throw new InvalidOperationException(
                    $"Read {donorCount} donor codes from the results of search {searchRequestId}, but the notification has " +
                    $"{notification.NumberOfResults} results. The result set is left in progress.");
            }

            await canonicalResultSetRepository.CompleteResultSet(claim);

            logger.SendEvent(StoredEventName,
                props: new Dictionary<string, string>
                {
                    {"SearchRequestId", searchRequestId},
                    {"ResultsBatched", notification.ResultsBatched.ToString()},
                    {"TookOver", claim.TookOver.ToString()}
                },
                metrics: new Dictionary<string, double>
                {
                    {"DonorCount", donorCount},
                    {"ChunkCount", chunkCount},
                    {"ElapsedMs", stopwatch.ElapsedMilliseconds}
                });
        }

        /// <summary>
        /// The store gets no claim when the set is complete: a repeat delivery of the message, after the set was stored.
        /// It also gets no claim when the retention job is deleting the set or has expired it, for example on a replay of a dead-lettered
        /// store message. The job never makes such a set storable again, so the store does not fail: a failure would only make Service Bus
        /// deliver the message again, until it goes to the dead-letter queue. A repeat search of the original search fails as expired.
        /// No other status gives no claim, so for any other status, or no set, the store fails.
        /// </summary>
        private async Task HandleStoreWithoutClaim(string searchRequestId)
        {
            var status = (await canonicalResultSetRepository.GetCanonicalResultSetSummary(searchRequestId))?.Status;
            switch (status)
            {
                case CanonicalResultSetStatus.Complete:
                    logger.SendTrace($"Original search results of search {searchRequestId} are already stored.");
                    return;
                case CanonicalResultSetStatus.Deleting:
                case CanonicalResultSetStatus.Expired:
                    logger.SendTrace(
                        $"The stored results of search {searchRequestId} have expired (status: {status}), so they are not stored again. " +
                        "A repeat search of this search fails as expired. To store the results again, see " +
                        "\"Storing the results of an expired search again\" in README_Support.",
                        LogLevel.Warn);
                    return;
                default:
                    throw new InvalidOperationException(
                        $"The result set of search {searchRequestId} gave no claim to store it, but its status is " +
                        $"{status?.ToString() ?? "not stored"}. The message fails, so that it is delivered again.");
            }
        }

        public async Task<bool> ApplySearchResultDiff(RepeatSearchHistoryRecord historyRecord, SearchResultDifferential searchResultDifferential)
        {
            var donorCodesToAdd = searchResultDifferential.NewResults.Select(d => d.ExternalDonorCode).ToList();

            return await canonicalResultSetRepository.ApplyDiffAndRecordRepeatSearch(
                historyRecord, donorCodesToAdd, searchResultDifferential.RemovedResults);
        }

        /// <summary>
        /// Reads only the donor codes: one batch file at a time for batched results, or as a stream for a single results file.
        /// </summary>
        private async IAsyncEnumerable<string> ReadDonorCodes(MatchingResultsNotification notification)
        {
            if (notification.ResultsBatched && !string.IsNullOrEmpty(notification.BatchFolderName))
            {
                var files = blobDownloader.DownloadFolderContentsFileByFile<DonorCodeOnlyResult>(
                    notification.BlobStorageContainerName, notification.BatchFolderName);

                await foreach (var results in files)
                {
                    foreach (var result in results)
                    {
                        yield return result.DonorCode;
                    }
                }

                yield break;
            }

            await using var stream = await blobDownloader.OpenRead(notification.BlobStorageContainerName, notification.ResultsFileName);
            await foreach (var donorCode in DonorCodeStreamReader.ReadDonorCodes(stream))
            {
                yield return donorCode;
            }
        }
    }
}
