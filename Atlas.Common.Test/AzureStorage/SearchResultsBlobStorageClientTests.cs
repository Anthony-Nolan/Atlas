using Atlas.Client.Models.Search.Results.Matching;
using Atlas.Client.Models.Search.Results.ResultSet;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.AzureStorage.Blob;
using NSubstitute;
using NUnit.Framework;
using System;

namespace Atlas.Common.Test.AzureStorage
{
    [TestFixture]
    public class SearchResultsBlobStorageClientTests
    {
        private const string BatchFolder = "batch-folder";

        private IAtlasLogger logger;
        private SearchResultsBlobStorageClient client;

        [SetUp]
        public void SetUp()
        {
            logger = Substitute.For<IAtlasLogger>();
            client = new SearchResultsBlobStorageClient("UseDevelopmentStorage=true", logger);
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void UploadResults_WhenBatchSizeIsNotPositive_ThrowsBeforeUploadingAnything(int batchSize)
        {
            var ex = Assert.ThrowsAsync<InvalidOperationException>(() =>
                client.UploadResults(Arg.Any<ResultSet<MatchingAlgorithmResult>>(), batchSize, BatchFolder));

            Assert.That(ex.Message, Does.Contain("searchResultsBatchSize"));
        }
    }
}
