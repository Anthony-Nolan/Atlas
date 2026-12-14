using System;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Test.SharedTestHelpers;
using Atlas.Common.Test.SharedTestHelpers.Builders;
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
                macImporter = new MacImporter(mockRepository, mockFetcher, mockLogger, mockNotificationSender);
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
        }

        [Test]
        public async Task GetLastSuccessfulImportTime_ReturnsTheTimeThatTheRepositoryReads()
        {
            var lastSuccessfulImportTime = fixture.Create<DateTimeOffset>();
            mockRepository.GetLastSuccessfulImportTime().Returns(lastSuccessfulImportTime);

            var result = await macImporter.GetLastSuccessfulImportTime();

            result.Should().Be(lastSuccessfulImportTime);
        }
    }
}