using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Client.Models.SupportMessages;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Notifications;
using Atlas.Common.Utils.Extensions;
using Atlas.DonorImport.ApplicationInsights;
using Atlas.DonorImport.Exceptions;
using Atlas.DonorImport.ExternalInterface.Models;
using Atlas.DonorImport.ExternalInterface.Settings;
using Atlas.DonorImport.FileSchema.Models;
using Atlas.DonorImport.Logger;
using MoreLinq;

namespace Atlas.DonorImport.Services
{
    public interface IDonorFileImporter
    {
        Task ImportDonorFile(DonorImportFile file);

        /// <summary>
        /// For a file whose import message went to the dead-letter queue: sends the failure result message, and the failed event with the
        /// category of an internal error. A bad file never goes there, because its import completes the message.
        /// </summary>
        /// <param name="fileLocation">The blob path of the file.</param>
        /// <param name="uploadTime">The upload time of the file, as <see cref="DonorImportFile.UploadTime"/> has it.</param>
        Task HandleDeadLetteredFile(string fileLocation, DateTime uploadTime);
    }

    internal class DonorFileImporter : IDonorFileImporter
    {
        private const int BatchSize = 10000;
        private readonly IDonorImportFileParser fileParser;
        private readonly IDonorRecordChangeApplier donorRecordChangeApplier;
        private readonly IDonorImportFileHistoryService donorImportFileHistoryService;
        private readonly INotificationSender notificationSender;
        private readonly IDonorImportLogService donorLogService;
        private readonly IDonorUpdateCategoriser donorUpdateCategoriser;
        private readonly DonorImportLoggingContext loggingContext;
        private readonly IAtlasLogger logger;
        private readonly IDonorImportMessageSender donorImportMessageSender;
        private readonly DonorImportSettings settings;
        private readonly IDonorImportEvents donorImportEvents;
        private readonly TimeProvider timeProvider;

        public DonorFileImporter(
            IDonorImportFileParser fileParser,
            IDonorRecordChangeApplier donorRecordChangeApplier,
            IDonorImportFileHistoryService donorImportFileHistoryService,
            INotificationSender notificationSender,
            IDonorImportLogService donorLogService,
            IDonorUpdateCategoriser donorUpdateCategoriser,
            DonorImportLoggingContext loggingContext,
            IDonorImportLogger<DonorImportLoggingContext> logger,
            IDonorImportMessageSender donorImportMessageSender,
            DonorImportSettings settings,
            IDonorImportEvents donorImportEvents,
            TimeProvider timeProvider)
        {
            this.fileParser = fileParser;
            this.donorRecordChangeApplier = donorRecordChangeApplier;
            this.donorImportFileHistoryService = donorImportFileHistoryService;
            this.notificationSender = notificationSender;
            this.donorLogService = donorLogService;
            this.donorUpdateCategoriser = donorUpdateCategoriser;
            this.loggingContext = loggingContext;
            this.logger = logger;
            this.donorImportMessageSender = donorImportMessageSender;
            this.settings = settings;
            this.donorImportEvents = donorImportEvents;
            this.timeProvider = timeProvider;
        }

        public async Task ImportDonorFile(DonorImportFile file)
        {
            var attemptStart = timeProvider.GetUtcNow().UtcDateTime;
            loggingContext.Filename = file.FileLocation;
            logger.SendTrace($"Beginning Donor Import for file '{file.FileLocation}'.");

            var importedDonorCount = 0;
            var invalidDonors = new List<SearchableDonorValidationResult>();
            int donorUpdatesToSkip = 0;
            using var lazyFile = fileParser.PrepareToLazilyParseDonorUpdates(file.Contents);

            try
            {
                var importRecord = await donorImportFileHistoryService.RegisterStartOfDonorImport(file);
                donorUpdatesToSkip = importRecord?.ImportedDonorsCount ?? 0;
                // A retry continues the counts and the start time of the history row, so the event describes the whole file.
                // SQL writes ImportBegin in UTC (GETUTCDATE()), so it can be subtracted from the UTC time now.
                var earlierFailedDonorCount = importRecord?.FailedDonorCount ?? 0;
                var importBegin = importRecord?.ImportBegin ?? attemptStart;

                if (donorUpdatesToSkip > 0)
                {
                    logger.SendTrace($"Donor Import: {donorUpdatesToSkip} donors have already been imported from this file and will be skipped.",
                        props: new Dictionary<string, string>
                        {
                            { "FileLocation", file.FileLocation }
                        });
                }

                var updateMode = lazyFile.ReadUpdateMode();
                if (updateMode == UpdateMode.Full && !settings.AllowFullModeImport)
                {
                    const string message = "Importing donors with Full mode is not allowed when allowFullModeImport is false.";
                    await FailImportAndNotify(file, message, $"Donor file: {file.FileLocation}", DonorImportBadFileType.FullModeNotAllowed);
                    return;
                }

                var donorUpdates = lazyFile.ReadLazyDonorUpdates();

                foreach (var donorUpdateBatch in donorUpdates.Skip(donorUpdatesToSkip).Batch(BatchSize))
                {
                    var categoriserResults = await donorUpdateCategoriser.Categorise(donorUpdateBatch, file.FileLocation);
                    var donorUpdatesToApply = donorLogService.FilterDonorUpdatesBasedOnUpdateTime(categoriserResults.ValidDonors, file.UploadTime);

                    var reifiedDonorBatch = await donorUpdatesToApply.ToListAsync();
                    await donorRecordChangeApplier.ApplyDonorRecordChangeBatch(reifiedDonorBatch, file, categoriserResults.InvalidDonors.Count);

                    invalidDonors.AddRange(categoriserResults.InvalidDonors);
                    importedDonorCount += reifiedDonorBatch.Count;
                    logger.SendTrace($"Batch complete - imported {reifiedDonorBatch.Count} donors this batch. Cumulatively {importedDonorCount} donors. ");
                }

                await donorImportFileHistoryService.RegisterSuccessfulDonorImport(file);

                logger.SendTrace(
                    $"Donor Import for file '{file.FileLocation}' complete. Imported {importedDonorCount} donor(s). Failed to import {invalidDonors.Count} donor(s).",
                    LogLevel.Info,
                    invalidDonors.Count == 0
                        ? null
                        : new Dictionary<string, string> { { "FailedDonorIds", $"[{invalidDonors.Select(d => d.DonorUpdate.RecordId).StringJoin(", ")}]" } });

                await donorImportMessageSender.SendSuccessMessage(file.FileLocation, importedDonorCount, invalidDonors);

                // Sent last: if the success message fails, the file is retried or dead-lettered, and only that outcome sends an event.
                donorImportEvents.SendFileCompleted(
                    file.FileLocation,
                    file.UploadTime,
                    lazyFile.RegistryCodes,
                    importedDonorCount: donorUpdatesToSkip + importedDonorCount,
                    failedDonorCount: earlierFailedDonorCount + invalidDonors.Count,
                    duration: timeProvider.GetUtcNow().UtcDateTime - importBegin);
            }
            catch (EmptyDonorFileException e)
            {
                const string summary = "Donor file was present but it was empty.";
                await FailImportAndNotify(file, summary, $"Donor file: {file.FileLocation}", DonorImportBadFileType.EmptyFile);
            }
            catch (MalformedDonorFileException e)
            {
                await FailImportAndNotify(file, e.Message, e.StackTrace, DonorImportBadFileType.MalformedFile);
            }
            catch (DonorFormatException e)
            {
                await FailImportAndNotify(file, e.Message, e.InnerException?.Message, DonorImportBadFileType.DonorFormatError);
            }
            catch (DuplicateDonorFileImportException e)
            {
                // Not failing the import, as it is already performed and there's already
                // a record for this file
                await SendFailedImportMessage(file.FileLocation, e.Message);
            }
            catch (DuplicateDonorException e)
            {
                await FailImportAndNotify(file, e.Message, e.InnerException?.Message, DonorImportBadFileType.DuplicateDonor);
            }
            catch (DonorNotFoundException e)
            {
                await FailImportAndNotify(file, e.Message, e.InnerException?.Message, DonorImportBadFileType.DonorNotFound);
            }
            catch (Exception e)
            {
                await donorImportFileHistoryService.RegisterUnexpectedDonorImportError(file);
                await SendFailedImportMessage(file.FileLocation, e.Message);

                logger.SendException(e, LogLevel.Warn, new Dictionary<string, string>
                {
                    { nameof(file.FileLocation), file.FileLocation },
                    { "ImportedDonorCount", importedDonorCount.ToString() },
                    { "ParsedDonorCount", lazyFile?.ParsedDonorCount.ToString() },
                    { "LastDonorCodeParsed", lazyFile?.LastSuccessfullyParsedDonorCode }
                });

                throw;
            }
        }

        public async Task HandleDeadLetteredFile(string fileLocation, DateTime uploadTime)
        {
            await donorImportMessageSender.SendFailureMessage(fileLocation, ImportFailureReason.RequestDeadlettered, string.Empty);
            donorImportEvents.SendFileDeadLettered(fileLocation, uploadTime);
        }

        private async Task FailImportAndNotify(DonorImportFile file, string message, string description, DonorImportBadFileType badFileType)
        {
            await SendFailedImportMessage(file.FileLocation, message);
            await RegisterImportAsPermenantlyFailed(file, message, description, badFileType);
        }

        private async Task RegisterImportAsPermenantlyFailed(
            DonorImportFile file, string message, string description, DonorImportBadFileType badFileType)
        {
            await donorImportFileHistoryService.RegisterFailedDonorImportWithPermanentError(file);
            donorImportEvents.SendBadFileFailed(file.FileLocation, file.UploadTime, badFileType);
            logger.SendTrace(message, LogLevel.Warn);
            await notificationSender.SendAlert(message, description, Priority.Medium, nameof(ImportDonorFile));
        }

        private async Task SendFailedImportMessage(string fileName, string failureReasonDescription) =>
            await donorImportMessageSender.SendFailureMessage(fileName, ImportFailureReason.ErrorDuringImport, failureReasonDescription);
    }
}