using Atlas.Client.Models.Search.Results;
using Atlas.Client.Models.Search.Results.ResultSet;
using Atlas.Common.ApplicationInsights;
using System;
using System.Threading.Tasks;

namespace Atlas.Common.AzureStorage.Blob
{
    public interface ISearchResultsBlobStorageClient
    {
        Task UploadResults<T>(ResultSet<T> searchResultSet, int searchResultsBatchSize, string batchFolder) where T : Result;
        Task UploadResults<T>(T results, string blobContainerName, string fileName);
    }

    public class SearchResultsBlobStorageClient : BlobUploader, ISearchResultsBlobStorageClient
    {
        public SearchResultsBlobStorageClient(string connectionString, IAtlasLogger logger)
            : base(connectionString, logger)
        {
        }

        public async Task UploadResults<T>(ResultSet<T> searchResultSet, int searchResultsBatchSize, string batchFolder) where T : Result
        {
            if (searchResultsBatchSize <= 0)
            {
                throw new InvalidOperationException(
                    $"{nameof(searchResultsBatchSize)} must be greater than 0 as search results are always batched.");
            }

            // Batches first, result set file last, so a failed batch upload doesn't leave a result set file behind.
            await ChunkAndUpload(searchResultSet.Results, searchResultsBatchSize, searchResultSet.BlobStorageContainerName, batchFolder);

            await UploadResults(searchResultSet, searchResultSet.BlobStorageContainerName, searchResultSet.ResultsFileName);
        }

        public async Task UploadResults<T>(T results, string blobContainerName, string fileName)
        {
            // Results will not be serialised if results are being batched
            await Upload(blobContainerName, fileName, results);
        }
    }
}
