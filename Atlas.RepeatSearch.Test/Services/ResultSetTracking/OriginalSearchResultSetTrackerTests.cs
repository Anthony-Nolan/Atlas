using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Client.Models.Search.Results.Matching;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.AzureStorage.Blob;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.RepeatSearch.Data.Models;
using Atlas.RepeatSearch.Data.Repositories;
using Atlas.RepeatSearch.Data.Settings;
using Atlas.RepeatSearch.Services.ResultSetTracking;
using Atlas.RepeatSearch.Test.TestHelpers.Builders;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;

namespace Atlas.RepeatSearch.Test.Services.ResultSetTracking
{
    [TestFixture]
    public class OriginalSearchResultSetTrackerTests
    {
        private const int ChunkSize = 2;

        private Fixture fixture;
        private IBlobDownloader blobDownloader;
        private ICanonicalResultSetRepository canonicalResultSetRepository;
        private IAtlasLogger logger;
        private List<List<string>> insertedChunks;
        private CanonicalResultSetStoreClaim claim;
        private string searchRequestId;
        private string container;
        private string resultsFileName;
        private string batchFolderName;

        private IOriginalSearchResultSetTracker originalSearchResultSetTracker;

        [SetUp]
        public void SetUp()
        {
            fixture = new Fixture();
            blobDownloader = Substitute.For<IBlobDownloader>();
            canonicalResultSetRepository = Substitute.For<ICanonicalResultSetRepository>();
            logger = Substitute.For<IAtlasLogger>();

            searchRequestId = fixture.Create<string>();
            container = fixture.Create<string>();
            resultsFileName = fixture.Create<string>();
            batchFolderName = fixture.Create<string>();
            claim = new CanonicalResultSetStoreClaim(fixture.Create<int>(), Guid.NewGuid(), false);

            canonicalResultSetRepository.StartStoringResultSet(default).ReturnsForAnyArgs(claim);
            // Copies each chunk, so the test does not depend on whether the tracker reuses its list.
            insertedChunks = new List<List<string>>();
            canonicalResultSetRepository
                .When(r => r.AddResultsChunk(Arg.Any<CanonicalResultSetStoreClaim>(), Arg.Any<IReadOnlyCollection<string>>()))
                .Do(call => insertedChunks.Add(call.ArgAt<IReadOnlyCollection<string>>(1).ToList()));

            originalSearchResultSetTracker = new OriginalSearchResultSetTracker(
                blobDownloader,
                canonicalResultSetRepository,
                new StoreOriginalSearchResultsBulkCopySettings { ChunkSize = ChunkSize },
                logger);
        }

        [Test]
        public async Task StoreOriginalSearchResults_ForBatchedResults_ReadsBatchFilesInChunksThenCompletesSet()
        {
            var donorCodes = fixture.CreateMany<string>(3).ToList();
            blobDownloader.DownloadFolderContentsFileByFile<DonorCodeOnlyResult>(container, batchFolderName)
                .Returns(ToAsyncEnumerable(
                    ToResults(donorCodes.Take(1)),
                    ToResults(donorCodes.Skip(1))));

            await originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            insertedChunks.Should().BeEquivalentTo(
                new[] { new[] { donorCodes[0], donorCodes[1] }, new[] { donorCodes[2] } }, o => o.WithStrictOrdering());
            Received.InOrder(() =>
            {
                canonicalResultSetRepository.StartStoringResultSet(searchRequestId);
                canonicalResultSetRepository.AddResultsChunk(claim, Arg.Any<IReadOnlyCollection<string>>());
                canonicalResultSetRepository.AddResultsChunk(claim, Arg.Any<IReadOnlyCollection<string>>());
                canonicalResultSetRepository.CompleteResultSet(claim);
            });
        }

        [Test]
        public async Task StoreOriginalSearchResults_WhenSetIsAlreadyComplete_DoesNotReadOrInsert()
        {
            canonicalResultSetRepository.StartStoringResultSet(default).ReturnsForAnyArgs((CanonicalResultSetStoreClaim)null);
            canonicalResultSetRepository.GetCanonicalResultSetSummary(searchRequestId)
                .Returns(new CanonicalResultSet { Status = CanonicalResultSetStatus.Complete });

            await originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            await AssertNothingReadOrWritten();
        }

        [TestCase(CanonicalResultSetStatus.Deleting)]
        [TestCase(CanonicalResultSetStatus.Expired)]
        public async Task StoreOriginalSearchResults_WhenSetHasExpired_DoesNotStoreAndDoesNotThrow(CanonicalResultSetStatus status)
        {
            canonicalResultSetRepository.StartStoringResultSet(default).ReturnsForAnyArgs((CanonicalResultSetStoreClaim)null);
            canonicalResultSetRepository.GetCanonicalResultSetSummary(searchRequestId)
                .Returns(new CanonicalResultSet { Status = status });

            var act = () => originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            await act.Should().NotThrowAsync();
            await AssertNothingReadOrWritten();
            logger.Received(1).SendTrace(
                Arg.Is<string>(m => m.Contains(searchRequestId)),
                LogLevel.Warn,
                Arg.Any<Dictionary<string, string>>());
        }

        [Test]
        public async Task StoreOriginalSearchResults_WhenNoClaimAndNoSet_Throws()
        {
            canonicalResultSetRepository.StartStoringResultSet(default).ReturnsForAnyArgs((CanonicalResultSetStoreClaim)null);
            canonicalResultSetRepository.GetCanonicalResultSetSummary(searchRequestId).Returns(null as CanonicalResultSet);

            var act = () => originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain(searchRequestId);
            await AssertNothingReadOrWritten();
        }

        [Test]
        public async Task StoreOriginalSearchResults_WithNoResults_CompletesEmptySetWithoutReading()
        {
            var notification = BuildNotification(0, batched: true);
            notification.BatchFolderName = null;

            await originalSearchResultSetTracker.StoreOriginalSearchResults(notification);

            blobDownloader.DidNotReceiveWithAnyArgs()
                .DownloadFolderContentsFileByFile<DonorCodeOnlyResult>(default, default);
            await canonicalResultSetRepository.DidNotReceiveWithAnyArgs().AddResultsChunk(default, default);
            await canonicalResultSetRepository.Received(1).CompleteResultSet(claim);
        }

        [Test]
        public async Task StoreOriginalSearchResults_WhenBatchFilesHaveFewerDonorsThanNotification_ThrowsAndDoesNotCompleteSet()
        {
            SetUpBatchedResults(fixture.CreateMany<string>(2));

            var act = () => originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            await act.Should().ThrowAsync<InvalidOperationException>();
            await canonicalResultSetRepository.Received().AddResultsChunk(claim, Arg.Any<IReadOnlyCollection<string>>());
            await canonicalResultSetRepository.DidNotReceiveWithAnyArgs().CompleteResultSet(default);
        }

        [Test]
        public async Task StoreOriginalSearchResults_WhenBatchFilesHaveMoreDonorsThanNotification_ThrowsAndDoesNotCompleteSet()
        {
            SetUpBatchedResults(fixture.CreateMany<string>(4));

            var act = () => originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            await act.Should().ThrowAsync<InvalidOperationException>();
            await canonicalResultSetRepository.Received().AddResultsChunk(claim, Arg.Any<IReadOnlyCollection<string>>());
            await canonicalResultSetRepository.DidNotReceiveWithAnyArgs().CompleteResultSet(default);
        }

        [Test]
        public async Task StoreOriginalSearchResults_SendsStoredEventWithCounts()
        {
            SetUpBatchedResults(fixture.CreateMany<string>(3));

            await originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            logger.Received(1).SendEvent(
                OriginalSearchResultSetTracker.StoredEventName,
                Arg.Any<LogLevel>(),
                Arg.Is<Dictionary<string, string>>(p => p["SearchRequestId"] == searchRequestId),
                Arg.Is<Dictionary<string, double>>(m => m["DonorCount"] == 3 && m["ChunkCount"] == 2));
        }

        [Test]
        public async Task StoreOriginalSearchResults_SendsStartTraceWithSearchSize()
        {
            SetUpBatchedResults(fixture.CreateMany<string>(3));

            await originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            logger.Received(1).SendTrace(
                Arg.Is<string>(m => m.StartsWith("Storing the original search results")),
                LogLevel.Info,
                Arg.Is<Dictionary<string, string>>(p =>
                    p["SearchRequestId"] == searchRequestId && p["NumberOfResults"] == "3" && p["ResultsBatched"] == "True"));
        }

        [Test]
        public async Task StoreOriginalSearchResults_WhenStoreFails_LogsExceptionWithSearchSizeAndRethrows()
        {
            SetUpBatchedResults(fixture.CreateMany<string>(3));
            var exception = new TimeoutException(fixture.Create<string>());
            canonicalResultSetRepository
                .AddResultsChunk(Arg.Any<CanonicalResultSetStoreClaim>(), Arg.Any<IReadOnlyCollection<string>>())
                .ThrowsAsync(exception);

            var act = () => originalSearchResultSetTracker.StoreOriginalSearchResults(BuildNotification(3, batched: true));

            (await act.Should().ThrowAsync<TimeoutException>()).Which.Should().BeSameAs(exception);
            logger.Received(1).SendException(
                exception,
                LogLevel.Error,
                Arg.Is<Dictionary<string, string>>(p => p["SearchRequestId"] == searchRequestId && p["NumberOfResults"] == "3"));
        }

        [Test]
        public async Task StoreOriginalSearchResults_SetsSearchRequestIdForTelemetryOfTheStore()
        {
            string searchRequestIdInStore = null;
            canonicalResultSetRepository
                .When(r => r.StartStoringResultSet(Arg.Any<string>()))
                .Do(_ => searchRequestIdInStore = SearchRequestContext.SearchRequestId);

            await originalSearchResultSetTracker.StoreOriginalSearchResults(BuildZeroResultsNotification());

            searchRequestIdInStore.Should().Be(searchRequestId);
        }

        [Test]
        public async Task StoreOriginalSearchResults_WhenResultsReportedButNotBatched_ThrowsWithoutReadingOrWritingAnything()
        {
            // BuildNotification leaves BatchFolderName null when batched is false.
            var notification = BuildNotification(5, batched: false);

            var act = () => originalSearchResultSetTracker.StoreOriginalSearchResults(notification);

            await act.Should().ThrowAsync<InvalidOperationException>();
            await AssertNothingReadOrWritten();
        }

        [Test]
        public async Task StoreOriginalSearchResults_WhenResultsReportedButBatchFolderNameIsMissing_ThrowsWithoutReadingOrWritingAnything()
        {
            var notification = BuildNotification(5, batched: true);
            notification.BatchFolderName = null;

            var act = () => originalSearchResultSetTracker.StoreOriginalSearchResults(notification);

            await act.Should().ThrowAsync<InvalidOperationException>();
            await AssertNothingReadOrWritten();
        }

        [Test]
        public async Task ApplySearchResultDiff_AddsNewDonorsAndRemovesRemovedDonorsWithHistoryRecordInOneCall()
        {
            var historyRecord = fixture.Create<RepeatSearchHistoryRecord>();
            var newDonorCodes = fixture.CreateMany<string>(2).ToArray();
            var removedDonorCodes = fixture.CreateMany<string>(2).ToArray();
            var diff = SearchResultDifferentialBuilder.New.WithNewResults(newDonorCodes).WithRemovedResults(removedDonorCodes).Build();

            await originalSearchResultSetTracker.ApplySearchResultDiff(historyRecord, diff);

            await canonicalResultSetRepository.Received(1).ApplyDiffAndRecordRepeatSearch(
                historyRecord,
                Arg.Is<IReadOnlyCollection<string>>(added => added.SequenceEqual(newDonorCodes)),
                Arg.Is<IReadOnlyCollection<string>>(removed => removed.SequenceEqual(removedDonorCodes)));
        }

        [Test]
        public async Task ApplySearchResultDiff_WithUpdatedDonors_NeitherAddsNorRemovesThem()
        {
            var diff = SearchResultDifferentialBuilder.New.WithUpdatedResults(fixture.CreateMany<string>(2).ToArray()).Build();

            await originalSearchResultSetTracker.ApplySearchResultDiff(fixture.Create<RepeatSearchHistoryRecord>(), diff);

            await canonicalResultSetRepository.Received(1).ApplyDiffAndRecordRepeatSearch(
                Arg.Any<RepeatSearchHistoryRecord>(),
                Arg.Is<IReadOnlyCollection<string>>(added => added.Count == 0),
                Arg.Is<IReadOnlyCollection<string>>(removed => removed.Count == 0));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ApplySearchResultDiff_ReturnsWhetherRepositoryAppliedDiff(bool applied)
        {
            canonicalResultSetRepository.ApplyDiffAndRecordRepeatSearch(default, default, default).ReturnsForAnyArgs(applied);

            var result = await originalSearchResultSetTracker.ApplySearchResultDiff(
                fixture.Create<RepeatSearchHistoryRecord>(), SearchResultDifferentialBuilder.New.Build());

            result.Should().Be(applied);
        }

        private void SetUpBatchedResults(IEnumerable<string> donorCodes)
        {
            var codes = donorCodes.ToList();
            blobDownloader.DownloadFolderContentsFileByFile<DonorCodeOnlyResult>(container, batchFolderName)
                .Returns(ToAsyncEnumerable(
                    ToResults(codes.Take(1)),
                    ToResults(codes.Skip(1))));
        }

        private MatchingResultsNotification BuildNotification(int numberOfResults, bool batched) => new()
        {
            SearchRequestId = searchRequestId,
            WasSuccessful = true,
            NumberOfResults = numberOfResults,
            BlobStorageContainerName = container,
            ResultsFileName = resultsFileName,
            ResultsBatched = batched,
            BatchFolderName = batched ? batchFolderName : null
        };

        private MatchingResultsNotification BuildZeroResultsNotification()
        {
            var notification = BuildNotification(0, batched: true);
            notification.BatchFolderName = null;
            return notification;
        }

        private async Task AssertNothingReadOrWritten()
        {
            blobDownloader.DidNotReceiveWithAnyArgs()
                .DownloadFolderContentsFileByFile<DonorCodeOnlyResult>(default, default);
            await canonicalResultSetRepository.DidNotReceiveWithAnyArgs().AddResultsChunk(default, default);
            await canonicalResultSetRepository.DidNotReceiveWithAnyArgs().CompleteResultSet(default);
        }

        private static DonorCodeOnlyResult[] ToResults(IEnumerable<string> donorCodes) =>
            donorCodes.Select(c => new DonorCodeOnlyResult { DonorCode = c }).ToArray();

#pragma warning disable CS1998 // Test data: nothing to await.
        private static async IAsyncEnumerable<IEnumerable<T>> ToAsyncEnumerable<T>(params IEnumerable<T>[] files)
#pragma warning restore CS1998
        {
            foreach (var file in files)
            {
                yield return file;
            }
        }
    }
}
