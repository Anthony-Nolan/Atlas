using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.MatchingAlgorithm.ApplicationInsights.ContextAwareLogging;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using Atlas.MatchingAlgorithm.Models.AzureManagement;
using Atlas.MatchingAlgorithm.Services.AzureManagement;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders.TransientSqlDatabase;
using Atlas.MatchingAlgorithm.Services.DataRefresh;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Notifications;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Precompute;
using Atlas.MatchingAlgorithm.Settings;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.DataRefresh;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.DataRefresh
{
    [TestFixture]
    public class DataRefreshCleanupServiceTests
    {
        private IMatchingAlgorithmImportLogger logger;
        private IAzureDatabaseNameProvider azureDatabaseNameProvider;
        private IActiveDatabaseProvider activeDatabaseProvider;
        private IAzureDatabaseManager azureDatabaseManager;
        private IDataRefreshHistoryRepository dataRefreshHistoryRepository;
        private IDataRefreshSupportNotificationSender notificationSender;
        private IDonorGenotypePrecomputationRunCanceller precomputationRunCanceller;
        private IDataRefreshEvents dataRefreshEvents;

        private Fixture fixture;

        private IDataRefreshCleanupService dataRefreshCleanupService;

        [SetUp]
        public void SetUp()
        {
            fixture = new Fixture();

            logger = Substitute.For<IMatchingAlgorithmImportLogger>();
            azureDatabaseNameProvider = Substitute.For<IAzureDatabaseNameProvider>();
            activeDatabaseProvider = Substitute.For<IActiveDatabaseProvider>();
            azureDatabaseManager = Substitute.For<IAzureDatabaseManager>();
            dataRefreshHistoryRepository = Substitute.For<IDataRefreshHistoryRepository>();
            notificationSender = Substitute.For<IDataRefreshSupportNotificationSender>();
            precomputationRunCanceller = Substitute.For<IDonorGenotypePrecomputationRunCanceller>();
            dataRefreshEvents = Substitute.For<IDataRefreshEvents>();

            dataRefreshCleanupService = BuildDataRefreshCleanupService();
        }

        [Test]
        public async Task RunDataRefreshCleanup_WhenNoJobsInProgress_DoesNotScaleDatabase()
        {
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord>());

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            await azureDatabaseManager.DidNotReceive().UpdateDatabaseSize(Arg.Any<string>(), Arg.Any<AzureDatabaseSize>(), Arg.Any<int?>());
        }

        [Test]
        public async Task RunDataRefreshCleanup_WhenNoJobsInProgress_DoesNotSendRequestManualTeardownNotification()
        {
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord>());

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            await notificationSender.DidNotReceive().SendRequestManualTeardownNotification();
        }

        [Test]
        public async Task RunDataRefreshCleanup_ScalesDormantDatabaseToDormantSize()
        {
            const string databaseName = "db-name";
            var dataRefreshSettings = new DataRefreshSettings {DormantDatabaseSize = "S1", DormantDatabaseAutoPauseTimeout = 120};

            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord> {new DataRefreshRecord()});
            azureDatabaseNameProvider.GetDatabaseName(Arg.Any<TransientDatabase>()).Returns(databaseName);
            dataRefreshCleanupService = BuildDataRefreshCleanupService(dataRefreshSettings);

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            await azureDatabaseManager.Received()
                .UpdateDatabaseSize(databaseName, AzureDatabaseSize.S1, dataRefreshSettings.DormantDatabaseAutoPauseTimeout);
        }

        [Test]
        public async Task RunDataRefreshCleanup_MarksAllInProgressRecordsAsComplete()
        {
            const int record1Id = 1;
            const int record2Id = 2;
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord>
            {
                new DataRefreshRecord {Id = record1Id},
                new DataRefreshRecord {Id = record2Id},
            });

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            await dataRefreshHistoryRepository.Received(1).CloseRecord(record1Id, Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<DateTime>());
            await dataRefreshHistoryRepository.Received(1).CloseRecord(record2Id, Arg.Any<bool>(), Arg.Any<string>(), Arg.Any<DateTime>());
        }

        [Test]
        public async Task RunDataRefreshCleanup_MarksAllInProgressRecordsAsFailed()
        {
            const int record1Id = 1;
            const int record2Id = 2;
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord>
            {
                new DataRefreshRecord {Id = record1Id},
                new DataRefreshRecord {Id = record2Id},
            });

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            await dataRefreshHistoryRepository.Received(1).CloseRecord(record1Id, false, Arg.Any<string>(), Arg.Any<DateTime>());
            await dataRefreshHistoryRepository.Received(1).CloseRecord(record2Id, false, Arg.Any<string>(), Arg.Any<DateTime>());
        }

        [Test]
        public async Task RunDataRefreshCleanup_SendsRequestManualTeardownNotification()
        {
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord> {new DataRefreshRecord()});

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            await notificationSender.Received().SendRequestManualTeardownNotification();
        }

        [Test]
        public async Task RunDataRefreshCleanup_CancelsThePrecomputationRunOfEachRecordItCloses()
        {
            var records = fixture.CreateMany<int>()
                .Select(id => DataRefreshRecordBuilder.New.With(r => r.Id, id).Build())
                .ToList();
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(records);

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            foreach (var record in records)
            {
                await precomputationRunCanceller.Received(1).CancelRun(record);
            }
        }

        [Test]
        public async Task RunDataRefreshCleanup_CancelsThePrecomputationRunAfterItClosesTheRecord()
        {
            var record = DataRefreshRecordBuilder.New.With(r => r.Id, fixture.Create<int>()).Build();
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord> {record});

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            Received.InOrder(() =>
            {
                dataRefreshHistoryRepository.CloseRecord(record.Id, false, Arg.Any<string>(), Arg.Any<DateTime>());
                precomputationRunCanceller.CancelRun(record);
            });
        }

        [Test]
        public async Task RunDataRefreshCleanup_WhenARecordIsPaused_ClosesItAsFailed_ThenCancelsItsRun()
        {
            var record = DataRefreshRecordBuilder.New
                .With(r => r.Id, fixture.Create<int>())
                .PausedForManualDecision()
                .Build();
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord> {record});

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            Received.InOrder(() =>
            {
                dataRefreshHistoryRepository.CloseRecord(record.Id, false, record.HlaNomenclatureVersion, Arg.Any<DateTime>());
                precomputationRunCanceller.CancelRun(record);
            });
        }

        [Test]
        public async Task RunDataRefreshCleanup_WhenNoJobsInProgress_DoesNotCancelAnyPrecomputationRun()
        {
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord>());

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            await precomputationRunCanceller.DidNotReceiveWithAnyArgs().CancelRun(null);
        }

        [Test]
        public async Task RunDataRefreshCleanup_SendsFailedEventWithCleanup_ForEachOpenRecord()
        {
            var records = fixture.CreateMany<int>()
                .Select(id => DataRefreshRecordBuilder.New.With(r => r.Id, id).Build())
                .ToList();
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(records);
            var closedAt = new Dictionary<int, DateTime>();
            dataRefreshHistoryRepository
                .When(r => r.CloseRecord(Arg.Any<int>(), false, Arg.Any<string>(), Arg.Any<DateTime>()))
                .Do(call => closedAt[call.ArgAt<int>(0)] = call.ArgAt<DateTime>(3));

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            closedAt.Keys.Should().BeEquivalentTo(records.Select(r => r.Id));
            foreach (var record in records)
            {
                dataRefreshEvents.Received(1).RefreshFailed(record, closedAt[record.Id], DataRefreshFailureType.Cleanup);
            }

            dataRefreshEvents.DidNotReceiveWithAnyArgs().RefreshSucceeded(default, default, default);
        }

        [Test]
        public async Task RunDataRefreshCleanup_WhenNoOpenRecord_SendsNoCompletedEvent()
        {
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord>());

            await dataRefreshCleanupService.RunDataRefreshCleanup();

            dataRefreshEvents.DidNotReceiveWithAnyArgs().RefreshSucceeded(default, default, default);
            dataRefreshEvents.DidNotReceiveWithAnyArgs().RefreshFailed(default, default, default, default);
        }

        private DataRefreshCleanupService BuildDataRefreshCleanupService(DataRefreshSettings dataRefreshSettings = null)
        {
            var settings = dataRefreshSettings ?? new DataRefreshSettings {DormantDatabaseSize = "S0"};

            return new DataRefreshCleanupService(
                logger,
                azureDatabaseNameProvider,
                activeDatabaseProvider,
                azureDatabaseManager,
                settings,
                dataRefreshHistoryRepository,
                notificationSender,
                precomputationRunCanceller,
                dataRefreshEvents);
        }
    }
}