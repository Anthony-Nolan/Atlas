using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.AzureStorage.Blob;
using Atlas.Common.Utils.Extensions;
using Atlas.Functions.Settings;
using Atlas.MatchPrediction.ExternalInterface.Models.MatchProbability;
using Microsoft.Extensions.Options;

namespace Atlas.Functions.Services.BlobStorageClients
{
    public interface IMatchPredictionRequestBlobClient
    {
        Task<IEnumerable<string>> UploadMatchProbabilityRequests(string searchRequestId, IEnumerable<MultipleDonorMatchProbabilityInput> requests);
    }

    internal class MatchPredictionRequestBlobClient : IMatchPredictionRequestBlobClient
    {
        private readonly BlobUploader blobUploader;
        private readonly string container;

        public MatchPredictionRequestBlobClient(IOptions<AzureStorageSettings> azureStorageSettings, IAtlasLogger logger)
        {
            blobUploader = new BlobUploader(azureStorageSettings.Value.MatchPredictionConnectionString, logger);
            container = azureStorageSettings.Value.MatchPredictionRequestsBlobContainer;
        }

        public async Task<IEnumerable<string>> UploadMatchProbabilityRequests(string searchRequestId, IEnumerable<MultipleDonorMatchProbabilityInput> requests)
        {
            var requestsWithNames = requests.Select(r => new KeyValuePair<string, MultipleDonorMatchProbabilityInput>($"{searchRequestId}/{r.MatchProbabilityRequestId}.json", r)).ToDictionary();
            await blobUploader.UploadMultiple(container, requestsWithNames);
            return requestsWithNames.Select(f => f.Key);
        }
    }
}
