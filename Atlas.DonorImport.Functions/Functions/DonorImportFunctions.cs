using System.IO;
using System.Threading.Tasks;
using Atlas.Common.AzureEventGrid;
using Atlas.DonorImport.ExternalInterface.Models;
using Atlas.DonorImport.Services;
using Microsoft.Azure.Functions.Worker;

namespace Atlas.DonorImport.Functions.Functions
{
    public class DonorImportFunctions
    {
        private readonly IDonorFileImporter donorFileImporter;
        private readonly IDonorImportFileHistoryService donorHistoryService;
        private readonly IDonorImportFailuresCleaner donorImportFailuresCleaner;

        public DonorImportFunctions(
            IDonorFileImporter donorFileImporter,
            IDonorImportFileHistoryService donorHistoryService,
            IDonorImportFailuresCleaner donorImportFailuresCleaner)
        {
            this.donorFileImporter = donorFileImporter;
            this.donorHistoryService = donorHistoryService;
            this.donorImportFailuresCleaner = donorImportFailuresCleaner;
        }

        [Function(nameof(ImportDonorFile))]
        public async Task ImportDonorFile(
            [ServiceBusTrigger(
                "%MessagingServiceBus:ImportFileTopic%",
                "%MessagingServiceBus:ImportFileSubscription%",
                Connection = "MessagingServiceBus:ConnectionString"
            )] EventGridSchema blobCreatedEvent, string messageId,
            [BlobInput("{data.url}", Connection = "AzureStorage:ConnectionString")] Stream blobStream // Raw JSON Text file containing donor updates in expected schema
        )
        {
            await donorFileImporter.ImportDonorFile(new DonorImportFile
            {
                Contents = blobStream,
                FileLocation = blobCreatedEvent.Subject,
                UploadTime = blobCreatedEvent.EventTime.UtcDateTime,
                MessageId = messageId
            });
        }

        [Function(nameof(CheckForStalledImport))]
        public async Task CheckForStalledImport([TimerTrigger("%DonorImport:FileCheckCronSchedule%")] TimerInfo timer)
        {
            await donorHistoryService.SendNotificationForStalledImports();
        }

        [Function(nameof(ImportDonorFileDeadLetterQueueListener))]
        public async Task ImportDonorFileDeadLetterQueueListener(
            [ServiceBusTrigger(
                "%MessagingServiceBus:ImportFileTopic%/Subscriptions/%MessagingServiceBus:ImportFileSubscription%/$DeadLetterQueue",
                "%MessagingServiceBus:ImportFileSubscription%",
                Connection = "MessagingServiceBus:ConnectionString")]
            EventGridSchema blobCreatedEvent)
        {
            await donorFileImporter.HandleDeadLetteredFile(blobCreatedEvent.Subject, blobCreatedEvent.EventTime.UtcDateTime);
        }

        [Function(nameof(DeleteDonorImportFailures))]
        public async Task DeleteDonorImportFailures([TimerTrigger("%FailureLogs:DeletionCronSchedule%")] TimerInfo timer)
        {
            await donorImportFailuresCleaner.DeleteExpiredDonorImportFailures();
        }
    }
}