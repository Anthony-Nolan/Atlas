using System;
using Atlas.Client.Models.SupportMessages;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Test.SharedTestHelpers;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.MultipleAlleleCodeDictionary.ApplicationInsights;
using Atlas.MultipleAlleleCodeDictionary.AzureStorage.Repositories;
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface;
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface.Models;
using Atlas.MultipleAlleleCodeDictionary.Services.MacImport;
using Atlas.MultipleAlleleCodeDictionary.Test.TestHelpers.Builders;
using NSubstitute;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.AzureStorage.TableStorage;
using Atlas.Common.Notifications;
using AutoFixture;
using AwesomeAssertions;
using Azure.Data.Tables;
using Microsoft.Extensions.Time.Testing;
using NSubstitute.ExceptionExtensions;

namespace Atlas.MultipleAlleleCodeDictionary.Test.UnitTests
{
    [TestFixture]
    internal class MacImporterTests
    {
        private IMacImporter macImporter;
        private IMacFetcher mockFetcher;
        private IMacRepository mockRepository;
        private IAtlasLogger mockLogger;
        private INotificationSender mockNotificationSender;
        private IMacImportEvents mockMacImportEvents;
        private FakeTimeProvider timeProvider;
        private Fixture fixture;

        [SetUp]
        public void Setup()
        {
            TestStackTraceHelper.CatchAndRethrowWithStackTraceInExceptionMessage(() =>
            {
                fixture = new Fixture();
                mockFetcher = Substitute.For<IMacFetcher>();
                mockRepository = Substitute.For<IMacRepository>();
                mockLogger = Substitute.For<IAtlasLogger>();
                mockNotificationSender = Substitute.For<INotificationSender>();
                mockMacImportEvents = Substitute.For<IMacImportEvents>();
                timeProvider = new FakeTimeProvider();
                macImporter = new MacImporter(mockRepository, mockFetcher, mockLogger, mockNotificationSender, mockMacImportEvents, timeProvider);
            });
        }

        [Test]
        public async Task ImportMacs_FetchesLatestMacs()
        {
            const string lastOldMac = "ZZZ";
            mockRepository.GetLastMacEntry().Returns(lastOldMac);

            await macImporter.ImportLatestMacs();

#pragma warning disable 4014
            // disabled warning as the method is async, but not awaitable

            mockFetcher.Received().FetchAndLazilyParseMacsSince(lastOldMac);

#pragma warning restore 4014
        }

        [Test]
        public async Task ImportMacs_OnlyStoresLatestMacs()
        {
            const string lastOldMac = "ZZZ";
            mockRepository.GetLastMacEntry().Returns(lastOldMac);

            const int numberOfNewMacs = 50;
            var newMacs = Enumerable.Range(0, numberOfNewMacs).Select(i => MacBuilder.New.Build()).ToList();
            mockFetcher.FetchAndLazilyParseMacsSince(default).ReturnsForAnyArgs(newMacs.ToAsyncEnumerable());

            await macImporter.ImportLatestMacs();

            await mockRepository.Received().InsertMacs(Arg.Is<IEnumerable<Mac>>(x => x.Count() == numberOfNewMacs));
        }

        [Test]
        public async Task ImportMacs_OnFailure_SendsAlert()
        {
            mockRepository.InsertMacs(default).ThrowsForAnyArgs(new Exception());

            try
            {
                await macImporter.ImportLatestMacs();
            }
            catch (Exception)
            {
                await mockNotificationSender.ReceivedWithAnyArgs().SendAlert(default, default, default, default);
            }
        }

        [Test]
        public async Task ImportMacs_WithNewMacs_RecordsTheSuccessfulImportAfterItStoresTheMacs()
        {
            var newMacs = MacBuilder.New.Build(3).ToList();
            mockFetcher.FetchAndLazilyParseMacsSince(default).ReturnsForAnyArgs(newMacs.ToAsyncEnumerable());

            await macImporter.ImportLatestMacs();

            Received.InOrder(() =>
            {
                mockRepository.InsertMacs(Arg.Any<IEnumerable<Mac>>());
                mockRepository.RecordSuccessfulImport();
            });
        }

        [Test]
        public async Task ImportMacs_WithNoNewMacs_RecordsTheSuccessfulImport()
        {
            mockFetcher.FetchAndLazilyParseMacsSince(default).ReturnsForAnyArgs(AsyncEnumerable.Empty<Mac>());

            await macImporter.ImportLatestMacs();

            await mockRepository.Received(1).RecordSuccessfulImport();
        }

        [Test]
        public async Task ImportMacs_WhenTheMacsAreStoredAfterTheMetadataIsSyncedAgain_RecordsTheSuccessfulImport()
        {
            mockRepository.InsertMacs(default).ReturnsForAnyArgs(
                Task.FromException(new AzureTableBatchInsertException(Array.Empty<ITableEntity>(), new Exception())),
                Task.CompletedTask);

            await macImporter.ImportLatestMacs();

            await mockRepository.Received(1).GetLastMacEntry(true);
            await mockRepository.Received(1).RecordSuccessfulImport();
        }

        [Test]
        public async Task ImportMacs_OnFailure_DoesNotRecordASuccessfulImport()
        {
            mockRepository.InsertMacs(default).ThrowsForAnyArgs(new Exception());

            var act = () => macImporter.ImportLatestMacs();

            await act.Should().ThrowAsync<Exception>();
            await mockRepository.DidNotReceive().RecordSuccessfulImport();
        }

        [Test]
        public async Task ImportMacs_WhenTheRecordOfTheSuccessfulImportFails_LogsTheExceptionAndDoesNotFailTheImport()
        {
            var exception = fixture.Create<Exception>();
            mockRepository.RecordSuccessfulImport().Throws(exception);

            var act = () => macImporter.ImportLatestMacs();

            await act.Should().NotThrowAsync();
            mockLogger.Received(1).SendException(exception);
            await mockNotificationSender.DidNotReceiveWithAnyArgs().SendAlert(default, default, default, default);
            mockMacImportEvents.ReceivedWithAnyArgs(1).ImportSucceeded(default, default);
            mockMacImportEvents.DidNotReceiveWithAnyArgs().ImportFailed(default, default, default);
        }

        [Test]
        public async Task ImportMacs_WithNewMacs_SendsTheSucceededEventWithTheCountAndTheDuration()
        {
            var newMacs = MacBuilder.New.Build(3).ToList();
            var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());
            mockFetcher.FetchAndLazilyParseMacsSince(default).ReturnsForAnyArgs(_ =>
            {
                timeProvider.Advance(duration);
                return newMacs.ToAsyncEnumerable();
            });

            await macImporter.ImportLatestMacs();

            mockMacImportEvents.Received(1).ImportSucceeded(newMacs.Count, duration);
            mockMacImportEvents.DidNotReceiveWithAnyArgs().ImportFailed(default, default, default);
        }

        [Test]
        public async Task ImportMacs_WithNoNewMacs_SendsTheSucceededEventWithACountOfZero()
        {
            mockFetcher.FetchAndLazilyParseMacsSince(default).ReturnsForAnyArgs(AsyncEnumerable.Empty<Mac>());

            await macImporter.ImportLatestMacs();

            mockMacImportEvents.Received(1).ImportSucceeded(0, Arg.Any<TimeSpan>());
        }

        [Test]
        public async Task ImportMacs_WhenTheReadOfTheLastMacFails_SendsTheFailedEventWithStorage_TheAlertAndTheException_AndRethrows()
        {
            var exception = fixture.Create<Exception>();
            var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());
            mockRepository.GetLastMacEntry().Returns(_ =>
            {
                timeProvider.Advance(duration);
                return Task.FromException<string>(exception);
            });

            var act = () => macImporter.ImportLatestMacs();

            (await act.Should().ThrowAsync<Exception>()).Which.Should().BeSameAs(exception);
            mockMacImportEvents.Received(1).ImportFailed(MacImportFailureType.Storage, exception, duration);
            await mockNotificationSender.Received(1).SendAlert("MAC Import failed", Arg.Any<string>(), Priority.High, Arg.Any<string>());
            mockLogger.Received(1).SendException(exception);
            mockMacImportEvents.DidNotReceiveWithAnyArgs().ImportSucceeded(default, default);
        }

        [Test]
        public async Task ImportMacs_WhenTheFetchOfTheMacFileFails_SendsTheFailedEventWithMacFile()
        {
            var exception = fixture.Create<Exception>();
            mockFetcher.FetchAndLazilyParseMacsSince(default).ThrowsForAnyArgs(exception);

            var act = () => macImporter.ImportLatestMacs();

            await act.Should().ThrowAsync<Exception>();
            mockMacImportEvents.Received(1).ImportFailed(MacImportFailureType.MacFile, exception, Arg.Any<TimeSpan>());
        }

        [Test]
        public async Task ImportMacs_WhenTheInsertFailsWithAnExceptionThatIsNotABatchFailure_SendsTheFailedEventWithStorage()
        {
            var exception = fixture.Create<Exception>();
            mockRepository.InsertMacs(default).ReturnsForAnyArgs(Task.FromException(exception));

            var act = () => macImporter.ImportLatestMacs();

            await act.Should().ThrowAsync<Exception>();
            mockMacImportEvents.Received(1).ImportFailed(MacImportFailureType.Storage, exception, Arg.Any<TimeSpan>());
            await mockRepository.DidNotReceive().GetLastMacEntry(true);
        }

        [Test]
        public async Task ImportMacs_WhenTheMacsAreStoredAfterTheMetadataIsSyncedAgain_SendsTheSucceededEventWithTheCountOfTheSecondFetch()
        {
            var firstMacs = MacBuilder.New.Build(3).ToList();
            var resyncedMacs = MacBuilder.New.Build(5).ToList();
            mockFetcher.FetchAndLazilyParseMacsSince(default).ReturnsForAnyArgs(firstMacs.ToAsyncEnumerable(), resyncedMacs.ToAsyncEnumerable());
            mockRepository.InsertMacs(default).ReturnsForAnyArgs(Task.FromException(NewBatchInsertException()), Task.CompletedTask);

            await macImporter.ImportLatestMacs();

            mockMacImportEvents.Received(1).ImportSucceeded(resyncedMacs.Count, Arg.Any<TimeSpan>());
            mockMacImportEvents.DidNotReceiveWithAnyArgs().ImportFailed(default, default, default);
        }

        [Test]
        public async Task ImportMacs_WhenTheInsertAfterTheMetadataIsSyncedAgainFails_SendsTheFailedEvent_TheAlertAndTheException_AndRethrows()
        {
            var exception = fixture.Create<Exception>();
            mockRepository.InsertMacs(default).ReturnsForAnyArgs(Task.FromException(NewBatchInsertException()), Task.FromException(exception));

            var act = () => macImporter.ImportLatestMacs();

            (await act.Should().ThrowAsync<Exception>()).Which.Should().BeSameAs(exception);
            mockMacImportEvents.Received(1).ImportFailed(MacImportFailureType.Storage, exception, Arg.Any<TimeSpan>());
            await mockNotificationSender.Received(1).SendAlert("MAC Import failed", Arg.Any<string>(), Priority.High, Arg.Any<string>());
            mockLogger.Received(1).SendException(exception);
            mockMacImportEvents.DidNotReceiveWithAnyArgs().ImportSucceeded(default, default);
        }

        [Test]
        public async Task ImportMacs_WhenTheFetchAfterTheMetadataIsSyncedAgainFails_SendsTheFailedEventWithMacFile()
        {
            var exception = fixture.Create<Exception>();
            mockFetcher.FetchAndLazilyParseMacsSince(default).ReturnsForAnyArgs(
                _ => MacBuilder.New.Build(3).ToAsyncEnumerable(),
                _ => throw exception);
            mockRepository.InsertMacs(default).ReturnsForAnyArgs(Task.FromException(NewBatchInsertException()));

            var act = () => macImporter.ImportLatestMacs();

            await act.Should().ThrowAsync<Exception>();
            mockMacImportEvents.Received(1).ImportFailed(MacImportFailureType.MacFile, exception, Arg.Any<TimeSpan>());
        }

        [Test]
        public async Task GetLastSuccessfulImportTime_ReturnsTheTimeThatTheRepositoryReads()
        {
            var lastSuccessfulImportTime = fixture.Create<DateTimeOffset>();
            mockRepository.GetLastSuccessfulImportTime().Returns(lastSuccessfulImportTime);

            var result = await macImporter.GetLastSuccessfulImportTime();

            result.Should().Be(lastSuccessfulImportTime);
        }

        private static AzureTableBatchInsertException NewBatchInsertException() =>
            new(Array.Empty<ITableEntity>(), new Exception());
    }
}