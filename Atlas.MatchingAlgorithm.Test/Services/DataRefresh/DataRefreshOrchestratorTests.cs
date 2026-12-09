using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Utils.Http;
using Atlas.MatchingAlgorithm.ApplicationInsights.ContextAwareLogging;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using Atlas.MatchingAlgorithm.Exceptions;
using Atlas.MatchingAlgorithm.Models.AzureManagement;
using Atlas.MatchingAlgorithm.Models.DataRefresh;
using Atlas.MatchingAlgorithm.Services.AzureManagement;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders.TransientSqlDatabase;
using Atlas.MatchingAlgorithm.Services.DataRefresh;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Notifications;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Precompute;
using Atlas.MatchingAlgorithm.Settings;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.DataRefresh;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.DataRefresh
{
    [TestFixture]
    public class DataRefreshOrchestratorTests
    {
        private IMatchingAlgorithmImportLogger logger;
        private IActiveDatabaseProvider activeDatabaseProvider;
        private IDataRefreshRunner dataRefreshRunner;
        private IDataRefreshHistoryRepository dataRefreshHistoryRepository;

        private IAzureDatabaseManager azureDatabaseManager;
        private IDataRefreshSupportNotificationSender dataRefreshSupportNotificationSender;
        private IDataRefreshCompletionNotifier dataRefreshCompletionNotifier;
        private IDonorGenotypePrecomputationRunCanceller precomputationRunCanceller;
        private IDataRefreshManualDecisionEvents manualDecisionEvents;
        private IDataRefreshEvents dataRefreshEvents;

        private IServiceScopeFactory serviceScopeFactory;

        private Fixture fixture;

        private IDataRefreshOrchestrator dataRefreshOrchestrator;
        private const string ExistingHlaVersion = "old";
        private const string NewHlaVersion = "new";
        private const int DefaultRecordId = 123;

        [SetUp]
        public void SetUp()
        {
            fixture = new Fixture();

            logger = Substitute.For<IMatchingAlgorithmImportLogger>();
            activeDatabaseProvider = Substitute.For<IActiveDatabaseProvider>();
            dataRefreshRunner = Substitute.For<IDataRefreshRunner>();
            dataRefreshHistoryRepository = Substitute.For<IDataRefreshHistoryRepository>();
            azureDatabaseManager = Substitute.For<IAzureDatabaseManager>();
            dataRefreshSupportNotificationSender = Substitute.For<IDataRefreshSupportNotificationSender>();
            dataRefreshCompletionNotifier = Substitute.For<IDataRefreshCompletionNotifier>();
            precomputationRunCanceller = Substitute.For<IDonorGenotypePrecomputationRunCanceller>();
            manualDecisionEvents = Substitute.For<IDataRefreshManualDecisionEvents>();
            dataRefreshEvents = Substitute.For<IDataRefreshEvents>();
            serviceScopeFactory = BuildServiceScopeFactoryResolving(dataRefreshHistoryRepository);

            dataRefreshRunner.RefreshData(default, default).ReturnsForAnyArgs(DataRefreshRunResult.Completed(NewHlaVersion));

            dataRefreshOrchestrator = BuildDataRefreshOrchestrator();

            var record = DataRefreshRecordBuilder.New
                .With(r => r.Id, DefaultRecordId)
                .Build();
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new[] {record});
            dataRefreshHistoryRepository.GetRecord(Arg.Any<int>()).Returns(record);

            // The happy path: this invocation takes the lease, holds it for the duration of the run, and gives it back.
            dataRefreshHistoryRepository.TryClaimRefreshLease(default, default, default, default).ReturnsForAnyArgs(true);
            dataRefreshHistoryRepository.TryRenewRefreshLease(default, default, default).ReturnsForAnyArgs(true);
            dataRefreshHistoryRepository.ReleaseRefreshLease(default, default).ReturnsForAnyArgs(true);
        }

        /// <summary>
        /// The lease heartbeat resolves its own DI scope per renewal, so that it does not share a DbContext with the run
        /// it is protecting. Resolving the same substitute keeps assertions about renewal simple.
        /// </summary>
        private static IServiceScopeFactory BuildServiceScopeFactoryResolving(IDataRefreshHistoryRepository historyRepository)
        {
            var scopedProvider = Substitute.For<IServiceProvider>();
            scopedProvider.GetService(typeof(IDataRefreshHistoryRepository)).Returns(historyRepository);

            var scope = Substitute.For<IServiceScope>();
            scope.ServiceProvider.Returns(scopedProvider);

            var scopeFactory = Substitute.For<IServiceScopeFactory>();
            scopeFactory.CreateScope().Returns(scope);
            return scopeFactory;
        }

        private DataRefreshOrchestrator BuildDataRefreshOrchestrator(DataRefreshSettings dataRefreshSettings = null)
        {
            var activeHlaVersionAccessor = Substitute.For<IActiveHlaNomenclatureVersionAccessor>();
            activeHlaVersionAccessor.DoesActiveHlaNomenclatureVersionExist().Returns(true);
            activeHlaVersionAccessor.GetActiveHlaNomenclatureVersion().Returns(ExistingHlaVersion);

            var settings = dataRefreshSettings ?? DataRefreshSettingsBuilder.New.Build();

            return new DataRefreshOrchestrator(
                logger,
                settings,
                activeDatabaseProvider,
                dataRefreshRunner,
                dataRefreshHistoryRepository,
                azureDatabaseManager,
                new AzureDatabaseNameProvider(settings),
                dataRefreshSupportNotificationSender,
                dataRefreshCompletionNotifier,
                precomputationRunCanceller,
                serviceScopeFactory,
                manualDecisionEvents,
                dataRefreshEvents
            );
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenNoIncompleteJobs_ThrowsException()
        {
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new List<DataRefreshRecord>());

            await dataRefreshOrchestrator.Invoking(r => r.OrchestrateDataRefresh(0)).Should().ThrowAsync<AtlasHttpException>();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WithMultipleIncompleteJobs_ThrowsException()
        {
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(DataRefreshRecordBuilder.New.Build(2));

            await dataRefreshOrchestrator.Invoking(r => r.OrchestrateDataRefresh(0)).Should().ThrowAsync<AtlasHttpException>();
        }

        [Test]
        public async Task OrchestrateDataRefresh_SendsNotification()
        {
            const int recordId = 20;
            const int currentAttemptNumber = 2;

            var record = DataRefreshRecordBuilder.New
                .With(r => r.Id, recordId)
                .With(r => r.RefreshAttemptedCount, currentAttemptNumber - 1)
                .Build();
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(new[] {record});

            await dataRefreshOrchestrator.OrchestrateDataRefresh(recordId);

            await dataRefreshSupportNotificationSender.ReceivedWithAnyArgs().SendInProgressNotification(recordId, currentAttemptNumber);
        }

        [Test]
        public async Task OrchestrateDataRefresh_UpdatesRunAttemptDetails()
        {
            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received().UpdateRunAttemptDetails(DefaultRecordId);
        }

        [Test]
        public async Task OrchestrateDataRefresh_TriggersRefresh()
        {
            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshRunner.Received().RefreshData(DefaultRecordId, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_EventuallyRecordsDataRefreshOccurredWithLatestWmdaVersion()
        {
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(DataRefreshRunResult.Completed(NewHlaVersion));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);
            await dataRefreshHistoryRepository.Received().CloseRecord(DefaultRecordId, true, NewHlaVersion, Arg.Any<DateTime>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenJobSuccessful_StoresRecordAsSuccess()
        {
            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received(1).CloseRecord(DefaultRecordId, true, Arg.Any<string>(), Arg.Any<DateTime>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenDataRefreshFails_LogsExceptionDetails()
        {
            const string exceptionMessage = "something very bad happened";
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Throws(new Exception(exceptionMessage));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            logger.Received().SendTrace(Arg.Is<string>(e => e.Contains(exceptionMessage)), LogLevel.Critical);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenDataRefreshFails_StoresSuccessFlagAsFalse()
        {
            const string exceptionMessage = "something very bad happened";
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Throws(new Exception(exceptionMessage));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received(1).CloseRecord(DefaultRecordId, false, Arg.Any<string>(), Arg.Any<DateTime>());
        }

        [Test]
        public async Task RefreshData_ScalesActiveDatabaseToDormantSize()
        {
            var settings = DataRefreshSettingsBuilder.New
                .With(s => s.DatabaseAName, "db-a")
                .With(s => s.DormantDatabaseSize, "S0")
                .With(s => s.DormantDatabaseAutoPauseTimeout, 60)
                .Build();
            dataRefreshOrchestrator = BuildDataRefreshOrchestrator(settings);
            activeDatabaseProvider.GetActiveDatabase().Returns(TransientDatabase.DatabaseA);

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await azureDatabaseManager.Received()
                .UpdateDatabaseSize(settings.DatabaseAName, AzureDatabaseSize.S0, settings.DormantDatabaseAutoPauseTimeout);
        }

        [Test]
        public async Task RefreshData_ScalesDownDatabaseThatWasActiveWhenTheJobStarted()
        {
            var settings = DataRefreshSettingsBuilder.New
                .With(s => s.DatabaseAName, "db-a")
                .With(s => s.DormantDatabaseSize, "S0")
                .Build();
            dataRefreshOrchestrator = BuildDataRefreshOrchestrator(settings);
            activeDatabaseProvider.GetActiveDatabase().Returns(TransientDatabase.DatabaseA);

            // Marking refresh record as complete will switch over which database is considered "active". Emulating this with mocks here.
            dataRefreshHistoryRepository.WhenForAnyArgs(r => r.CloseRecord(default, default, default, default)).Do(x =>
            {
                activeDatabaseProvider.GetActiveDatabase().Returns(TransientDatabase.DatabaseB);
            });

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await azureDatabaseManager.Received().UpdateDatabaseSize(settings.DatabaseAName, AzureDatabaseSize.S0, Arg.Any<int?>());
        }

        [Test]
        public async Task RefreshData_WhenRefreshFails_DoesNotScaleActiveDatabaseToDormantSize()
        {
            var settings = DataRefreshSettingsBuilder.New
                .With(s => s.DatabaseAName, "db-a")
                .With(s => s.DormantDatabaseSize, "S0")
                .Build();
            dataRefreshOrchestrator = BuildDataRefreshOrchestrator(settings);
            activeDatabaseProvider.GetActiveDatabase().Returns(TransientDatabase.DatabaseA);
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Throws(new Exception());

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await azureDatabaseManager.DidNotReceive().UpdateDatabaseSize(settings.DatabaseAName, AzureDatabaseSize.S0, Arg.Any<int?>());
        }

        [Test]
        public async Task RefreshData_NotifiesOnSuccess()
        {
            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshCompletionNotifier.ReceivedWithAnyArgs().NotifyOfSuccess(default);
        }

        [Test]
        public async Task RefreshData_NotifiesOnFailure()
        {
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Throws(new Exception());

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshCompletionNotifier.ReceivedWithAnyArgs().NotifyOfFailure(default);
        }

        #region Failures after the record is closed

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshFailsAndCompletionMessageCannotBePublished_StillClosesRecordAsFailed()
        {
            GivenTheRefreshFails();
            GivenNoCompletionMessageCanBePublished();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received(1).CloseRecord(DefaultRecordId, false, Arg.Any<string>(), Arg.Any<DateTime>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshFailsAndCompletionMessageCannotBePublished_DoesNotThrow()
        {
            // A throw makes Service Bus deliver the request again. While the record stayed open, each delivery ran the failed
            // refresh again, until the request was dead-lettered.
            GivenTheRefreshFails();
            GivenNoCompletionMessageCanBePublished();

            var act = () => dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await act.Should().NotThrowAsync();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshFailsAndCompletionMessageCannotBePublished_LogsThePublishFailure()
        {
            GivenTheRefreshFails();
            var publishFailure = GivenNoCompletionMessageCanBePublished();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            logger.Received().SendTrace(Arg.Is<string>(message => message.Contains(publishFailure)), LogLevel.Error);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshFails_ClosesRecordBeforeNotifyingOfFailure()
        {
            // The notifications must only go out for a closed record. If they went out first, a failure to send them could
            // stop the record from being closed.
            GivenTheRefreshFails();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            Received.InOrder(() =>
            {
                dataRefreshHistoryRepository.CloseRecord(DefaultRecordId, false, Arg.Any<string>(), Arg.Any<DateTime>());
                dataRefreshCompletionNotifier.NotifyOfFailure(DefaultRecordId);
            });
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenSuccessMessageCannotBePublished_DoesNotStoreRecordAsFailed()
        {
            // Only the success publish fails, as in a short Service Bus outage. Then a later failure publish can work, and the
            // record can be marked as failed after it was marked successful. That would send searches back to the old database.
            dataRefreshCompletionNotifier.NotifyOfSuccess(Arg.Any<int>()).ThrowsAsync(new Exception(fixture.Create<string>()));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received(1).CloseRecord(DefaultRecordId, true, Arg.Any<string>(), Arg.Any<DateTime>());
            await dataRefreshHistoryRepository.DidNotReceive().CloseRecord(DefaultRecordId, false, Arg.Any<string>(), Arg.Any<DateTime>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenSuccessMessageCannotBePublished_DoesNotReportRefreshAsFailed()
        {
            GivenNoCompletionMessageCanBePublished();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshCompletionNotifier.DidNotReceiveWithAnyArgs().NotifyOfFailure(default);
            logger.DidNotReceive().SendTrace(Arg.Any<string>(), LogLevel.Critical);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenSuccessMessageCannotBePublished_LogsThePublishFailure()
        {
            var publishFailure = GivenNoCompletionMessageCanBePublished();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            logger.Received().SendTrace(Arg.Is<string>(message => message.Contains(publishFailure)), LogLevel.Error);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenSuccessMessageCannotBePublished_DoesNotThrow()
        {
            GivenNoCompletionMessageCanBePublished();

            var act = () => dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await act.Should().NotThrowAsync();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenOldDatabaseCannotBeScaledDown_DoesNotStoreRecordAsFailed()
        {
            // The record is already closed as successful, and the refreshed database is already the active one. Marking the
            // record as failed would send searches back to the old database.
            GivenTheOldDatabaseCannotBeScaledDown();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received(1).CloseRecord(DefaultRecordId, true, Arg.Any<string>(), Arg.Any<DateTime>());
            await dataRefreshHistoryRepository.DidNotReceive().CloseRecord(DefaultRecordId, false, Arg.Any<string>(), Arg.Any<DateTime>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenOldDatabaseCannotBeScaledDown_SendsTeardownFailureAlert()
        {
            GivenTheOldDatabaseCannotBeScaledDown();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshSupportNotificationSender.Received().SendTeardownFailureAlert(DefaultRecordId);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenOldDatabaseCannotBeScaledDown_StillNotifiesOfSuccess()
        {
            GivenTheOldDatabaseCannotBeScaledDown();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshCompletionNotifier.Received().NotifyOfSuccess(DefaultRecordId);
            await dataRefreshCompletionNotifier.DidNotReceiveWithAnyArgs().NotifyOfFailure(default);
        }

        private void GivenTheRefreshFails()
        {
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Throws(new Exception(fixture.Create<string>()));
        }

        /// <summary>
        /// Every publish to the completion topic fails, as it does when the topic does not exist, or when Service Bus is still
        /// unavailable after all send retries.
        /// </summary>
        /// <returns>The message of the exception that each publish throws.</returns>
        private string GivenNoCompletionMessageCanBePublished()
        {
            var publishFailure = fixture.Create<string>();
            dataRefreshCompletionNotifier.NotifyOfSuccess(Arg.Any<int>()).ThrowsAsync(new Exception(publishFailure));
            dataRefreshCompletionNotifier.NotifyOfFailure(Arg.Any<int>()).ThrowsAsync(new Exception(publishFailure));
            return publishFailure;
        }

        private void GivenTheOldDatabaseCannotBeScaledDown()
        {
            azureDatabaseManager.UpdateDatabaseSize(Arg.Any<string>(), Arg.Any<AzureDatabaseSize>(), Arg.Any<int?>())
                .ThrowsAsync(new Exception(fixture.Create<string>()));
        }

        #endregion

        #region The donor genotype precomputation run

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshFails_CancelsThePrecomputationRunOfTheRecord()
        {
            GivenTheRefreshFails();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await precomputationRunCanceller.Received(1).CancelRun(Arg.Is<DataRefreshRecord>(r => r.Id == DefaultRecordId));
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshFails_CancelsThePrecomputationRunAfterTheFailureIsReported()
        {
            // The removal of the staging data waits for the statements of the workers, so it must not delay the record or the
            // notifications.
            GivenTheRefreshFails();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            Received.InOrder(() =>
            {
                dataRefreshHistoryRepository.CloseRecord(DefaultRecordId, false, Arg.Any<string>(), Arg.Any<DateTime>());
                dataRefreshCompletionNotifier.NotifyOfFailure(DefaultRecordId);
                precomputationRunCanceller.CancelRun(Arg.Is<DataRefreshRecord>(r => r.Id == DefaultRecordId));
            });
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenJobSuccessful_DoesNotCancelThePrecomputationRun()
        {
            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await precomputationRunCanceller.DidNotReceiveWithAnyArgs().CancelRun(null);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenLeaseIsLostMidRun_DoesNotCancelThePrecomputationRun()
        {
            // The invocation that took the lease over continues the stage, and with it the run.
            GivenTheLeaseIsLostDuringA(refresh: token => token.ThrowIfCancellationRequested());

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await precomputationRunCanceller.DidNotReceiveWithAnyArgs().CancelRun(null);
        }

        #endregion

        #region Run-level lease

        [Test]
        public async Task OrchestrateDataRefresh_WhenLeaseCannotBeClaimed_DoesNotRunAnyStage()
        {
            RefuseTheLeaseClaim();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshRunner.DidNotReceiveWithAnyArgs().RefreshData(default, default);
            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().UpdateRunAttemptDetails(default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenLeaseCannotBeClaimed_DoesNotThrow()
        {
            // Throwing here would propagate out of the function and trigger the Service Bus redelivery that the lease
            // exists to make harmless.
            RefuseTheLeaseClaim();

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId)).Should().NotThrowAsync();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenLeaseCannotBeClaimed_DoesNotNotifySupportOfRunInProgress()
        {
            RefuseTheLeaseClaim();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshSupportNotificationSender.DidNotReceiveWithAnyArgs().SendInProgressNotification(default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenLeaseCannotBeClaimed_DoesNotInspectIncompleteJobRecords()
        {
            // The claim must come first. A request naming an already-completed record would otherwise reach
            // FetchIncompleteJobRecord, which throws, dead-letters, and triggers a cleanup that scales down whichever
            // database is dormant - potentially in the middle of a live refresh.
            RefuseTheLeaseClaim();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            dataRefreshHistoryRepository.DidNotReceive().GetIncompleteRefreshJobs();
        }

        [Test]
        public async Task OrchestrateDataRefresh_ClaimsLeaseAgainstTheRequestedRecord()
        {
            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received().TryClaimRefreshLease(
                DefaultRecordId, Arg.Any<Guid>(), Arg.Any<DateTime>(), TimeSpan.FromMinutes(30));
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenJobSuccessful_ReleasesLease()
        {
            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received().ReleaseRefreshLease(DefaultRecordId, Arg.Any<Guid>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenDataRefreshFails_ReleasesLease()
        {
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Throws(new Exception());

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.Received().ReleaseRefreshLease(DefaultRecordId, Arg.Any<Guid>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenOrchestrationThrows_StillReleasesLease()
        {
            // A refresh that ends by throwing is retried by Service Bus. If the lease were not released, the retry would
            // arrive as a new invocation, be refused, and silently do nothing until the lease expired.
            dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Returns(DataRefreshRecordBuilder.New.Build(2));

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId)).Should().ThrowAsync<AtlasHttpException>();

            await dataRefreshHistoryRepository.Received().ReleaseRefreshLease(DefaultRecordId, Arg.Any<Guid>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_ReleasesLeaseHeldByTheClaimingInvocation()
        {
            Guid? claimedBy = null;
            dataRefreshHistoryRepository
                .TryClaimRefreshLease(Arg.Any<int>(), Arg.Do<Guid>(owner => claimedBy = owner), Arg.Any<DateTime>(), Arg.Any<TimeSpan>())
                .Returns(true);

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            claimedBy.Should().NotBeNull();
            await dataRefreshHistoryRepository.Received().ReleaseRefreshLease(DefaultRecordId, claimedBy.Value);
        }

        [Test]
        public async Task OrchestrateDataRefresh_ClaimsLeaseUnderTheInvocationIdSuppliedByTheCaller()
        {
            // RunDataRefresh logs this id on arrival and passes it here. The two only corroborate each other if the same
            // value reaches the LeaseOwner column, which is what lets telemetry and the record be read together to
            // establish whether invocations overlapped.
            var invocationId = Guid.NewGuid();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId, invocationId);

            await dataRefreshHistoryRepository.Received().TryClaimRefreshLease(
                DefaultRecordId, invocationId, Arg.Any<DateTime>(), Arg.Any<TimeSpan>());
            await dataRefreshHistoryRepository.Received().ReleaseRefreshLease(DefaultRecordId, invocationId);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenLeaseIsLostMidRun_CancelsTheRefresh()
        {
            var wasCancelled = false;
            GivenTheLeaseIsLostDuringA(refresh: token =>
            {
                wasCancelled = true;
                token.ThrowIfCancellationRequested();
            });

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            wasCancelled.Should().BeTrue();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenLeaseIsLostMidRun_DoesNotCloseOutTheRecord()
        {
            // The record now belongs to whichever invocation took the lease over. Marking it complete, or reporting a
            // failure against it, would sabotage that invocation's run.
            GivenTheLeaseIsLostDuringA(refresh: token => token.ThrowIfCancellationRequested());

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().CloseRecord(default, default, default, default);
            await dataRefreshCompletionNotifier.DidNotReceiveWithAnyArgs().NotifyOfFailure(default);
            await dataRefreshCompletionNotifier.DidNotReceiveWithAnyArgs().NotifyOfSuccess(default);
        }

        [TestCase(0, 60, TestName = "Zero lease duration")]
        [TestCase(30, 0, TestName = "Zero renewal interval")]
        [TestCase(1, 60, TestName = "Renewal interval equal to lease duration")]
        [TestCase(1, 45, TestName = "Fewer than two renewal attempts per lease")]
        public async Task OrchestrateDataRefresh_WithInvalidLeaseTimings_ThrowsWithoutRunningAnyStage(
            int leaseDurationMinutes,
            int renewalIntervalSeconds)
        {
            var settings = DataRefreshSettingsBuilder.New
                .With(s => s.LeaseDurationMinutes, leaseDurationMinutes)
                .With(s => s.LeaseRenewalIntervalSeconds, renewalIntervalSeconds)
                .Build();
            dataRefreshOrchestrator = BuildDataRefreshOrchestrator(settings);

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId)).Should().ThrowAsync<Exception>();

            await dataRefreshRunner.DidNotReceiveWithAnyArgs().RefreshData(default, default);
            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().TryClaimRefreshLease(default, default, default, default);
        }

        private void RefuseTheLeaseClaim()
        {
            dataRefreshHistoryRepository.TryClaimRefreshLease(default, default, default, default).ReturnsForAnyArgs(false);
        }

        /// <summary>
        /// Sets up an invocation whose renewals are all refused - i.e. it has been fenced by another invocation - and
        /// whose refresh runs until the resulting cancellation reaches it.
        /// </summary>
        /// <remarks>
        /// Uses the shortest timings the orchestrator will accept, so that the heartbeat ticks within the lifetime of a
        /// unit test rather than after the production default of a minute.
        /// </remarks>
        private void GivenTheLeaseIsLostDuringA(Action<CancellationToken> refresh)
        {
            var settings = DataRefreshSettingsBuilder.New
                .With(s => s.LeaseDurationMinutes, 1)
                .With(s => s.LeaseRenewalIntervalSeconds, 1)
                .Build();
            dataRefreshOrchestrator = BuildDataRefreshOrchestrator(settings);

            dataRefreshHistoryRepository.TryRenewRefreshLease(default, default, default).ReturnsForAnyArgs(false);

            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                var cancellationToken = call.Arg<CancellationToken>();
                cancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                refresh(cancellationToken);
                return DataRefreshRunResult.Completed(NewHlaVersion);
            });
        }

        #endregion

        #region Host shutdown

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheHostShutsDownDuringTheRun_StopsTheRunAndThrows()
        {
            // Throwing makes the invocation fail, so that Service Bus delivers the request again and the next invocation
            // continues the record.
            using var shutdown = new CancellationTokenSource();
            GivenTheHostShutsDownDuringTheRun(shutdown);

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId, null, shutdown.Token))
                .Should().ThrowAsync<OperationCanceledException>();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheHostShutsDownDuringTheRun_ReleasesTheLease()
        {
            using var shutdown = new CancellationTokenSource();
            GivenTheHostShutsDownDuringTheRun(shutdown);

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId, null, shutdown.Token))
                .Should().ThrowAsync<OperationCanceledException>();

            await dataRefreshHistoryRepository.Received().ReleaseRefreshLease(DefaultRecordId, Arg.Any<Guid>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheHostShutsDownDuringTheRun_DoesNotCloseTheRecordOrNotify()
        {
            // The record continues from its last completed stage on the next delivery of the request.
            using var shutdown = new CancellationTokenSource();
            GivenTheHostShutsDownDuringTheRun(shutdown);

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId, null, shutdown.Token))
                .Should().ThrowAsync<OperationCanceledException>();

            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().CloseRecord(default, default, default, default);
            await dataRefreshCompletionNotifier.DidNotReceiveWithAnyArgs().NotifyOfFailure(default);
            await precomputationRunCanceller.DidNotReceiveWithAnyArgs().CancelRun(null);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheRunFailsWhileTheHostShutsDown_DoesNotCloseTheRecordAndThrows()
        {
            // The shutdown itself can make a stage fail with an exception that is not a cancellation, for example a
            // closed connection. The stages completed so far must not be thrown away.
            using var shutdown = new CancellationTokenSource();
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns<DataRefreshRunResult>(_ =>
            {
                shutdown.Cancel();
                throw new InvalidOperationException("The connection was closed.");
            });

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId, null, shutdown.Token))
                .Should().ThrowAsync<InvalidOperationException>();

            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().CloseRecord(default, default, default, default);
            await dataRefreshCompletionNotifier.DidNotReceiveWithAnyArgs().NotifyOfFailure(default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheHostShutsDownDuringTheRun_ShortensTheLeaseToTwoRenewalIntervals()
        {
            // If the process is stopped before the lease is released, the short lease lets the next delivery of the
            // request claim the record soon.
            dataRefreshOrchestrator = BuildDataRefreshOrchestrator(ShortLeaseTimings());
            var renewalExpiries = new List<DateTime>();
            dataRefreshHistoryRepository
                .TryRenewRefreshLease(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Do<DateTime>(expiry => renewalExpiries.Add(expiry)))
                .Returns(true);
            using var shutdown = new CancellationTokenSource();
            GivenTheHostShutsDownDuringTheRun(shutdown);
            var shutdownStartedUtc = DateTime.UtcNow;

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId, null, shutdown.Token))
                .Should().ThrowAsync<OperationCanceledException>();

            renewalExpiries.Should().NotBeEmpty();
            renewalExpiries.Should().OnlyContain(expiry => expiry < shutdownStartedUtc.AddSeconds(10));
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenAnotherInvocationHoldsAShortLease_WaitsForItAndClaimsTheRecord()
        {
            // The invocation of a host that shut down holds a short lease, or one that ended moments ago.
            dataRefreshHistoryRepository.TryClaimRefreshLease(default, default, default, default).ReturnsForAnyArgs(false, true);
            GivenTheRecordIsHeldByAnotherInvocationUntil(DateTime.UtcNow.AddSeconds(-10));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshRunner.Received().RefreshData(DefaultRecordId, Arg.Any<CancellationToken>());
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheShortLeaseIsStillHeldAfterTheWait_ThrowsWithoutRunningAnyStage()
        {
            // Only one more try, so that two invocations never wait for each other in a loop. Then throws, so that Service Bus
            // delivers the request again: the stopping invocation cannot, because its own delivery was already abandoned.
            RefuseTheLeaseClaim();
            GivenTheRecordIsHeldByAnotherInvocationUntil(DateTime.UtcNow.AddSeconds(-10));

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId))
                .Should().ThrowAsync<DataRefreshShortLeaseStillHeldException>();

            await dataRefreshHistoryRepository.ReceivedWithAnyArgs(2).TryClaimRefreshLease(default, default, default, default);
            await dataRefreshRunner.DidNotReceiveWithAnyArgs().RefreshData(default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheRecordIsHeldWithANormalLeaseAfterTheWait_RefusesWithoutThrowing()
        {
            // Another invocation claimed the record during the wait, and now holds a normal lease: the request is not needed.
            RefuseTheLeaseClaim();
            dataRefreshHistoryRepository.FindRecord(DefaultRecordId).Returns(
                HeldByAnotherInvocationUntil(DateTime.UtcNow.AddSeconds(-10)),
                HeldByAnotherInvocationUntil(DateTime.UtcNow.AddMinutes(30)));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.ReceivedWithAnyArgs(2).TryClaimRefreshLease(default, default, default, default);
            await dataRefreshRunner.DidNotReceiveWithAnyArgs().RefreshData(default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenAnotherInvocationHoldsANormalLease_RefusesAtOnce()
        {
            // A duplicate delivery while a running invocation holds the lease.
            RefuseTheLeaseClaim();
            GivenTheRecordIsHeldByAnotherInvocationUntil(DateTime.UtcNow.AddMinutes(29));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.ReceivedWithAnyArgs(1).TryClaimRefreshLease(default, default, default, default);
            await dataRefreshRunner.DidNotReceiveWithAnyArgs().RefreshData(default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheRecordWithAShortLeaseIsClosed_RefusesAtOnce()
        {
            RefuseTheLeaseClaim();
            dataRefreshHistoryRepository.FindRecord(DefaultRecordId).Returns(DataRefreshRecordBuilder.New
                .With(r => r.Id, DefaultRecordId)
                .With(r => r.LeaseOwner, Guid.NewGuid())
                .With(r => r.LeaseExpiresUtc, DateTime.UtcNow.AddSeconds(-10))
                .SuccessfullyCompleted()
                .Build());

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.ReceivedWithAnyArgs(1).TryClaimRefreshLease(default, default, default, default);
        }

        /// <summary>
        /// The shortest timings the orchestrator accepts, so that the heartbeat ticks within the lifetime of a unit test.
        /// </summary>
        private static DataRefreshSettings ShortLeaseTimings() => DataRefreshSettingsBuilder.New
            .With(s => s.LeaseDurationMinutes, 1)
            .With(s => s.LeaseRenewalIntervalSeconds, 1)
            .Build();

        /// <summary>
        /// Sets up a refresh during which the host starts to shut down. The refresh goes on for a moment, as a stage does
        /// until its next batch boundary, and then stops on the cancellation.
        /// </summary>
        private void GivenTheHostShutsDownDuringTheRun(CancellationTokenSource shutdown)
        {
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns<DataRefreshRunResult>(call =>
            {
                shutdown.Cancel();
                Thread.Sleep(TimeSpan.FromSeconds(1));
                call.Arg<CancellationToken>().ThrowIfCancellationRequested();
                return DataRefreshRunResult.Completed(NewHlaVersion);
            });
        }

        private void GivenTheRecordIsHeldByAnotherInvocationUntil(DateTime leaseExpiresUtc)
        {
            dataRefreshHistoryRepository.FindRecord(DefaultRecordId).Returns(HeldByAnotherInvocationUntil(leaseExpiresUtc));
        }

        private static DataRefreshRecord HeldByAnotherInvocationUntil(DateTime leaseExpiresUtc) => DataRefreshRecordBuilder.New
            .With(r => r.Id, DefaultRecordId)
            .With(r => r.LeaseOwner, Guid.NewGuid())
            .With(r => r.LeaseExpiresUtc, leaseExpiresUtc)
            .Build();

        #endregion

        #region The pause for a manual decision

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheRefreshPauses_DoesNotCloseNotifyOrCancel()
        {
            GivenTheRefreshPauses();

            var act = () => dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await act.Should().NotThrowAsync();
            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().CloseRecord(default, default, default, default);
            await dataRefreshCompletionNotifier.DidNotReceiveWithAnyArgs().NotifyOfSuccess(default);
            await dataRefreshCompletionNotifier.DidNotReceiveWithAnyArgs().NotifyOfFailure(default);
            await precomputationRunCanceller.DidNotReceiveWithAnyArgs().CancelRun(default);
            await azureDatabaseManager.DidNotReceiveWithAnyArgs().UpdateDatabaseSize(default, default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheRefreshPauses_PausesTheRecordAndReleasesTheLeaseInOneUpdate_InsteadOfThePlainRelease()
        {
            GivenTheRefreshPauses();
            var invocationId = Guid.NewGuid();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId, invocationId);

            await dataRefreshHistoryRepository.Received(1).TryPauseAndReleaseLease(DefaultRecordId, invocationId, Arg.Any<DateTime>());
            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().ReleaseRefreshLease(default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheRecordIsPaused_SendsThePausedEvent()
        {
            var report = GivenTheRefreshPauses();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            manualDecisionEvents.Received(1).Paused(DefaultRecordId, report);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenThePauseUpdateChangesNoRow_LogsAWarningAndSendsNoEvent()
        {
            GivenTheRefreshPauses();
            dataRefreshHistoryRepository.TryPauseAndReleaseLease(default, default, default).ReturnsForAnyArgs(false);

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            logger.Received().SendTrace(Arg.Is<string>(message => message.Contains("did not pause")), LogLevel.Warn);
            manualDecisionEvents.DidNotReceiveWithAnyArgs().Paused(default, default);
            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().ReleaseRefreshLease(default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenThePauseUpdateThrows_LogsAnErrorThenReleasesTheLease()
        {
            GivenTheRefreshPauses();
            var failure = fixture.Create<string>();
            var invocationId = Guid.NewGuid();
            dataRefreshHistoryRepository.TryPauseAndReleaseLease(default, default, default).ThrowsAsyncForAnyArgs(new Exception(failure));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId, invocationId);

            Received.InOrder(() =>
            {
                logger.SendTrace(Arg.Is<string>(message => message.Contains(failure)), LogLevel.Error);
                dataRefreshHistoryRepository.ReleaseRefreshLease(DefaultRecordId, invocationId);
            });
            manualDecisionEvents.DidNotReceiveWithAnyArgs().Paused(default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheRefreshCompletes_DoesNotPauseTheRecord()
        {
            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            await dataRefreshHistoryRepository.DidNotReceiveWithAnyArgs().TryPauseAndReleaseLease(default, default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheClaimIsRefusedForAPausedRecord_LogsTheDecisionEndpoint()
        {
            RefuseTheLeaseClaim();
            dataRefreshHistoryRepository.GetRecord(DefaultRecordId).Returns(
                DataRefreshRecordBuilder.New.With(r => r.Id, DefaultRecordId).PausedForManualDecision().Build());

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            logger.Received().SendTrace(Arg.Is<string>(message => message.Contains(ResolvePausedDataRefreshRequest.EndpointName)));
        }

        private DonorGenotypePrecomputationFailureReport GivenTheRefreshPauses()
        {
            var report = fixture.Create<DonorGenotypePrecomputationFailureReport>();
            dataRefreshRunner.RefreshData(default, default).ReturnsForAnyArgs(DataRefreshRunResult.Paused(report));
            dataRefreshHistoryRepository.TryPauseAndReleaseLease(default, default, default).ReturnsForAnyArgs(true);
            return report;
        }

        #endregion

        #region The completed event

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshSucceeds_SendsSucceededEvent_WithEndTimeOfTheRecord()
        {
            var closedAt = CaptureTheEndTimeOfTheClose(wasSuccessful: true);

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            closedAt().Should().NotBeNull();
            dataRefreshEvents.Received(1).RefreshSucceeded(IsTheDefaultRecord(), NewHlaVersion, closedAt().Value);
            dataRefreshEvents.DidNotReceiveWithAnyArgs().RefreshFailed(default, default, default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshFails_SendsFailedEvent_WithErrorAndExceptionType()
        {
            var closedAt = CaptureTheEndTimeOfTheClose(wasSuccessful: false);
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Throws(new InvalidOperationException(fixture.Create<string>()));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            closedAt().Should().NotBeNull();
            dataRefreshEvents.Received(1).RefreshFailed(
                IsTheDefaultRecord(), closedAt().Value, DataRefreshFailureType.Error, typeof(InvalidOperationException));
            dataRefreshEvents.DidNotReceiveWithAnyArgs().RefreshSucceeded(default, default, default);
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenRefreshFailsAfterTheVersionRead_SendsFailedEvent_WithTheHlaVersionOfTheRun()
        {
            var hlaVersion = fixture.Create<string>();
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns<Task<DataRefreshRunResult>>(async _ =>
            {
                // As the runner does: it sets the version on the record that it reads in the same scope as the orchestrator.
                var record = await dataRefreshHistoryRepository.GetRecord(DefaultRecordId);
                record.HlaNomenclatureVersion = hlaVersion;
                throw new InvalidOperationException(fixture.Create<string>());
            });

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            dataRefreshEvents.Received(1).RefreshFailed(
                Arg.Is<DataRefreshRecord>(r => r.Id == DefaultRecordId && r.HlaNomenclatureVersion == hlaVersion),
                Arg.Any<DateTime>(),
                DataRefreshFailureType.Error,
                typeof(InvalidOperationException));
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenClosingAsSuccessfulThrows_SendsFailedEventOnly()
        {
            dataRefreshHistoryRepository.CloseRecord(DefaultRecordId, true, Arg.Any<string>(), Arg.Any<DateTime>())
                .ThrowsAsync(new TimeoutException(fixture.Create<string>()));

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            dataRefreshEvents.DidNotReceiveWithAnyArgs().RefreshSucceeded(default, default, default);
            dataRefreshEvents.Received(1)
                .RefreshFailed(IsTheDefaultRecord(), Arg.Any<DateTime>(), DataRefreshFailureType.Error, typeof(TimeoutException));
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenRunStopsOnASqlError_SendsNoCompletedEvent()
        {
            // A SqlException has no public constructor. The request is delivered again, and the next delivery continues the record.
            var sqlException = (SqlException)RuntimeHelpers.GetUninitializedObject(typeof(SqlException));
            dataRefreshRunner.RefreshData(Arg.Any<int>(), Arg.Any<CancellationToken>()).Throws(sqlException);

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId)).Should().ThrowAsync<SqlException>();

            ShouldHaveSentNoCompletedEvent();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheHostShutsDownDuringTheRun_SendsNoCompletedEvent()
        {
            using var shutdown = new CancellationTokenSource();
            GivenTheHostShutsDownDuringTheRun(shutdown);

            await dataRefreshOrchestrator.Invoking(o => o.OrchestrateDataRefresh(DefaultRecordId, null, shutdown.Token))
                .Should().ThrowAsync<OperationCanceledException>();

            ShouldHaveSentNoCompletedEvent();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenLeaseIsLostMidRun_SendsNoCompletedEvent()
        {
            GivenTheLeaseIsLostDuringA(refresh: token => token.ThrowIfCancellationRequested());

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            ShouldHaveSentNoCompletedEvent();
        }

        [Test]
        public async Task OrchestrateDataRefresh_WhenTheRefreshPauses_SendsNoCompletedEvent()
        {
            GivenTheRefreshPauses();

            await dataRefreshOrchestrator.OrchestrateDataRefresh(DefaultRecordId);

            ShouldHaveSentNoCompletedEvent();
        }

        /// <returns>The end time that the close of the record as <paramref name="wasSuccessful"/> got, or null before the close.</returns>
        private Func<DateTime?> CaptureTheEndTimeOfTheClose(bool wasSuccessful)
        {
            DateTime? closedAt = null;
            dataRefreshHistoryRepository
                .When(r => r.CloseRecord(DefaultRecordId, wasSuccessful, Arg.Any<string>(), Arg.Any<DateTime>()))
                .Do(call => closedAt = call.ArgAt<DateTime>(3));
            return () => closedAt;
        }

        private static DataRefreshRecord IsTheDefaultRecord() => Arg.Is<DataRefreshRecord>(r => r.Id == DefaultRecordId);

        private void ShouldHaveSentNoCompletedEvent()
        {
            dataRefreshEvents.DidNotReceiveWithAnyArgs().RefreshSucceeded(default, default, default);
            dataRefreshEvents.DidNotReceiveWithAnyArgs().RefreshFailed(default, default, default, default);
        }

        #endregion
    }
}