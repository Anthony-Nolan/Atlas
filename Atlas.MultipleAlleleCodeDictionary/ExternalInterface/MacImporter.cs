using Atlas.Common.ApplicationInsights;
using Atlas.MultipleAlleleCodeDictionary.ApplicationInsights;
using Atlas.MultipleAlleleCodeDictionary.AzureStorage.Repositories;
using Atlas.MultipleAlleleCodeDictionary.Services.MacImport;
using System;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Client.Models.SupportMessages;
using Atlas.Common.AzureStorage.TableStorage;
using Atlas.Common.Notifications;

namespace Atlas.MultipleAlleleCodeDictionary.ExternalInterface
{
    public interface IMacImporter
    {
        public Task ImportLatestMacs();
        public Task RecreateMacTable();

        /// <returns>
        /// The end of the last successful MAC import, also of an import that stored no new MACs. Null before the first successful
        /// import that recorded its success.
        /// </returns>
        public Task<DateTimeOffset?> GetLastSuccessfulImportTime();
    }

    internal class MacImporter : IMacImporter
    {
        private const string TracePrefix = "Mac Import: ";

        private readonly IMacRepository macRepository;
        private readonly IMacFetcher macFetcher;
        private readonly IAtlasLogger logger;
        private readonly INotificationSender notificationSender;
        private readonly IMacImportEvents macImportEvents;
        private readonly TimeProvider timeProvider;

        public MacImporter(
            IMacRepository macRepository,
            IMacFetcher macFetcher,
            IAtlasLogger logger,
            INotificationSender notificationSender,
            IMacImportEvents macImportEvents,
            TimeProvider timeProvider)
        {
            this.macRepository = macRepository;
            this.macFetcher = macFetcher;
            this.logger = logger;
            this.notificationSender = notificationSender;
            this.macImportEvents = macImportEvents;
            this.timeProvider = timeProvider;
        }

        public async Task RecreateMacTable()
        {
            await macRepository.TruncateMacTable();
            await ImportLatestMacs();
        }

        public async Task ImportLatestMacs()
        {
            logger.SendTrace($"{TracePrefix}Mac Import started");
            var start = timeProvider.GetTimestamp();
            var failureType = MacImportFailureType.Storage;
            int addedMacCount;

            // One outer catch, so that a failure of the re-sync attempt also sends the failed event, the alert and the exception.
            try
            {
                try
                {
                    var lastEntryBeforeInsert = await macRepository.GetLastMacEntry();
                    logger.SendTrace($"{TracePrefix}The last MAC entry found was: {lastEntryBeforeInsert}");

                    failureType = MacImportFailureType.MacFile;
                    var newMacs = await macFetcher.FetchAndLazilyParseMacsSince(lastEntryBeforeInsert).ToListAsync();

                    logger.SendTrace($"{TracePrefix}Attempting to insert {newMacs.Count} new MACs");
                    failureType = MacImportFailureType.Storage;
                    addedMacCount = newMacs.Count;
                    await macRepository.InsertMacs(newMacs);
                }
                catch (AzureTableBatchInsertException)
                {
                    logger.SendTrace(
                        $"{TracePrefix}Failed to insert MACs. Assuming this is due to de-synced metadata - " +
                        "re-syncing metadata (this may take some time)",
                        LogLevel.Error);

                    failureType = MacImportFailureType.Storage;
                    var lastEntryBeforeInsert = await macRepository.GetLastMacEntry(true);

                    failureType = MacImportFailureType.MacFile;
                    var newMacs = await macFetcher.FetchAndLazilyParseMacsSince(lastEntryBeforeInsert).ToListAsync();

                    logger.SendTrace($"{TracePrefix}Attempting to insert {newMacs.Count} new MACs");
                    failureType = MacImportFailureType.Storage;
                    addedMacCount = newMacs.Count;
                    await macRepository.InsertMacs(newMacs);
                }
            }
            catch (Exception e)
            {
                macImportEvents.ImportFailed(failureType, e, timeProvider.GetElapsedTime(start));
                await notificationSender.SendAlert("MAC Import failed", "Failed to import MACs, check AI logs for error details.", Priority.High,
                    nameof(MacImporter));
                logger.SendException(e);
                throw;
            }

            // The MACs are already stored, so a failure to record the time of the import must not fail the import or send its
            // failure alert. The next successful import records the time again.
            try
            {
                await macRepository.RecordSuccessfulImport();
            }
            catch (Exception e)
            {
                logger.SendException(e);
            }

            macImportEvents.ImportSucceeded(addedMacCount, timeProvider.GetElapsedTime(start));
            logger.SendTrace($"{TracePrefix}Successfully finished MAC Import");
        }

        /// <inheritdoc />
        public async Task<DateTimeOffset?> GetLastSuccessfulImportTime()
        {
            return await macRepository.GetLastSuccessfulImportTime();
        }
    }
}