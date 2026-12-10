using System;
using System.Linq;
using System.Threading.Tasks;
using Atlas.MatchingAlgorithm.ApplicationInsights.ContextAwareLogging;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using Atlas.MatchingAlgorithm.Models.AzureManagement;
using Atlas.MatchingAlgorithm.Services.AzureManagement;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders.TransientSqlDatabase;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Notifications;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Precompute;
using Atlas.MatchingAlgorithm.Settings;
using EnumStringValues;

namespace Atlas.MatchingAlgorithm.Services.DataRefresh
{
    public interface IDataRefreshCleanupService
    {
        /// <summary>
        /// Runs appropriate clean up after a data refresh job - i.e. scaling down the dormant database, and re-enabling donor update functions.
        /// This should only ever be run manually, and only if the server dies in the middle of data-refresh, as the normal teardown will not have run.
        /// It closes each open record as failed, and cancels the donor genotype precomputation run of the record.
        /// It also closes a record that is paused for a manual decision, and clears its pause and its pending decision. As
        /// for any record, it sends no failure alert and no completion message.
        /// For each record that it closes, it sends the "Data refresh completed" event, with the failure type
        /// <see cref="DataRefreshFailureType.Cleanup"/>.
        /// </summary>
        Task RunDataRefreshCleanup();
    }

    public class DataRefreshCleanupService : IDataRefreshCleanupService
    {
        private readonly IMatchingAlgorithmImportLogger logger;
        private readonly IAzureDatabaseNameProvider azureDatabaseNameProvider;
        private readonly IActiveDatabaseProvider activeDatabaseProvider;
        private readonly IAzureDatabaseManager azureDatabaseManager;
        private readonly DataRefreshSettings dataRefreshSettings;
        private readonly IDataRefreshHistoryRepository dataRefreshHistoryRepository;
        private readonly IDataRefreshSupportNotificationSender notificationSender;
        private readonly IDonorGenotypePrecomputationRunCanceller precomputationRunCanceller;
        private readonly IDataRefreshEvents dataRefreshEvents;

        public DataRefreshCleanupService(
            IMatchingAlgorithmImportLogger logger,
            IAzureDatabaseNameProvider azureDatabaseNameProvider,
            IActiveDatabaseProvider activeDatabaseProvider,
            IAzureDatabaseManager azureDatabaseManager,
            DataRefreshSettings dataRefreshSettings,
            IDataRefreshHistoryRepository dataRefreshHistoryRepository,
            IDataRefreshSupportNotificationSender notificationSender,
            IDonorGenotypePrecomputationRunCanceller precomputationRunCanceller,
            IDataRefreshEvents dataRefreshEvents
        )
        {
            this.logger = logger;
            this.azureDatabaseNameProvider = azureDatabaseNameProvider;
            this.activeDatabaseProvider = activeDatabaseProvider;
            this.azureDatabaseManager = azureDatabaseManager;
            this.dataRefreshSettings = dataRefreshSettings;
            this.dataRefreshHistoryRepository = dataRefreshHistoryRepository;
            this.notificationSender = notificationSender;
            this.precomputationRunCanceller = precomputationRunCanceller;
            this.dataRefreshEvents = dataRefreshEvents;
        }

        public async Task RunDataRefreshCleanup()
        {
            if (IsCleanupNecessary())
            {
                logger.SendTrace("DATA REFRESH: Manual Teardown requested. This indicates that the data refresh failed unexpectedly.");
                await notificationSender.SendRequestManualTeardownNotification();

                await ScaleDatabase();
                await UpdateStalledDataRefreshHistoryRecords();
            }
            else
            {
                logger.SendTrace("Data Refresh cleanup triggered, but no in progress jobs detected. Cleanup is not necessary.");
            }
        }

        private bool IsCleanupNecessary()
        {
            // This assumes that the method will not be called when a job is actually in progress, only when a job has finished without appropriate teardown 
            return dataRefreshHistoryRepository.GetIncompleteRefreshJobs().Any();
        }

        private async Task ScaleDatabase()
        {
            var targetSize = dataRefreshSettings.DormantDatabaseSize.ParseToEnum<AzureDatabaseSize>();
            var targetAutoPause = dataRefreshSettings.DormantDatabaseAutoPauseTimeout;
            var databaseName = azureDatabaseNameProvider.GetDatabaseName(activeDatabaseProvider.GetDormantDatabase());
            logger.SendTrace($"DATA REFRESH CLEANUP: Scaling database: {databaseName} to size {targetSize}");
            await azureDatabaseManager.UpdateDatabaseSize(databaseName, targetSize, targetAutoPause);
        }

        private async Task UpdateStalledDataRefreshHistoryRecords()
        {
            var dataRefreshRecords = dataRefreshHistoryRepository.GetIncompleteRefreshJobs().ToList();
            foreach (var job in dataRefreshRecords)
            {
                // The close also clears the pause and the pending decision: a closed record needs no decision.
                var refreshEndUtc = DateTime.UtcNow;
                await dataRefreshHistoryRepository.CloseRecord(job.Id, false, job.HlaNomenclatureVersion, refreshEndUtc);
                dataRefreshEvents.RefreshFailed(job, refreshEndUtc, DataRefreshFailureType.Cleanup);

                // A closed record does not continue, so its precomputation run must stop too.
                await precomputationRunCanceller.CancelRun(job);
            }
        }
    }
}