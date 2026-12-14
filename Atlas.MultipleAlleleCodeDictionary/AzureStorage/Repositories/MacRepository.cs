using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.AzureStorage.TableStorage;
using Atlas.MultipleAlleleCodeDictionary.AzureStorage.Models;
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface.Models;
using Atlas.MultipleAlleleCodeDictionary.Services;
using Azure;
using Azure.Data.Tables;

namespace Atlas.MultipleAlleleCodeDictionary.AzureStorage.Repositories
{
    internal interface IMacRepository
    {
        /// <param name="bypassMetadata">
        /// Defaults to false.
        /// When set, will not use the efficient stored metadata to work out the latest seen MAC, and instead will work it out from the data.
        /// This is *very slow*, and as such should only be done when absolutely necessary, e.g. the metadata has strayed out of sync from the real data.
        /// </param>
        public Task<string> GetLastMacEntry(bool bypassMetadata = false);
        public Task InsertMacs(IEnumerable<Mac> macCodes);
        public Task<Mac> GetMac(string macCode);
        public Task<IReadOnlyCollection<Mac>> GetAllMacs();

        /// <summary>
        /// Streams every MAC one page at a time, without materialising the whole table.
        /// Use this rather than <see cref="GetAllMacs"/> when warming an in-memory cache.
        /// </summary>
        public IAsyncEnumerable<Mac> StreamAllMacs();

        public Task TruncateMacTable();

        /// <summary>
        /// Upserts the <see cref="LastSuccessfulMacImportMetadataEntity"/>, so that the server sets its timestamp to now.
        /// </summary>
        public Task RecordSuccessfulImport();

        /// <returns>
        /// The timestamp of the <see cref="LastSuccessfulMacImportMetadataEntity"/>: the end of the last successful import. Null
        /// when no import has recorded its success.
        /// </returns>
        public Task<DateTimeOffset?> GetLastSuccessfulImportTime();
    }

    internal class MacRepository : IMacRepository
    {
        private readonly IAtlasLogger logger;
        private readonly IMacTableClientProvider tableProvider;

        private readonly string NonMetaDataFilter = TableClient.CreateQueryFilter($"PartitionKey ne {LastStoredMacMetadataEntity.MetadataPartitionKey}");

        /// <remarks>
        /// Builds no client and makes no call: this repository is scoped, and match prediction opens a scope per donor.
        /// See <see cref="IMacTableClientProvider"/>.
        /// </remarks>
        public MacRepository(IMacTableClientProvider tableProvider, IAtlasLogger logger)
        {
            this.logger = logger;
            this.tableProvider = tableProvider;
        }

        public async Task<string> GetLastMacEntry(bool bypassMetadata)
        {
            if (bypassMetadata)
            {
                return await CalculateLastMacEntry();
            }
            var lastMacEntryFromMetadata = await FetchLastMacEntryFromMetadata();
            return lastMacEntryFromMetadata ?? await CalculateLastMacEntry();
        }

        public async Task InsertMacs(IEnumerable<Mac> macs)
        {
            var orderedMacs = macs.InOrderOfDefinition().ToList();
            if (!orderedMacs.Any())
            {
                return;
            }

            var latestMac = orderedMacs.Last();
            var macEntities = orderedMacs.Select(mac => new MacEntity(mac));
            var table = await tableProvider.GetTable();
            await table.BatchInsert(macEntities);
            await StoreLatestMacRecord(latestMac.Code);
        }

        public async Task<Mac> GetMac(string macCode)
        {
            var table = await tableProvider.GetTable();
            var macEntity = await table.GetByPartitionAndRowKey<MacEntity>(macCode.AsPartitionKey(), macCode.AsRowKey());
            if (macEntity == null)
            {
                throw new MacNotFoundException(macCode);
            }

            return new Mac(macEntity);
        }

        public async Task<IReadOnlyCollection<Mac>> GetAllMacs()
        {
            var table = await tableProvider.GetTable();
            var result = await table.ExecuteQueryAsync<MacEntity>(NonMetaDataFilter);
            return result.Select(x => new Mac(x)).ToList().AsReadOnly();
        }

        /// <inheritdoc />
        public async IAsyncEnumerable<Mac> StreamAllMacs()
        {
            // QueryAsync returns a streaming AsyncPageable, so only one page of entities is held at a time.
            var table = await tableProvider.GetTable();
            await foreach (var entity in table.QueryAsync<MacEntity>(NonMetaDataFilter))
            {
                yield return new Mac(entity);
            }
        }

        /// <inheritdoc />
        public async Task RecordSuccessfulImport()
        {
            var table = await tableProvider.GetTable();
            await table.UpsertEntityAsync(new LastSuccessfulMacImportMetadataEntity(), TableUpdateMode.Replace);
        }

        /// <inheritdoc />
        public async Task<DateTimeOffset?> GetLastSuccessfulImportTime()
        {
            var table = await tableProvider.GetTable();
            var metadataEntity = await table.GetByPartitionAndRowKey<LastSuccessfulMacImportMetadataEntity>(
                LastStoredMacMetadataEntity.MetadataPartitionKey,
                LastSuccessfulMacImportMetadataEntity.LastSuccessfulImportRowKey);

            return metadataEntity?.Timestamp;
        }

        private async Task StoreLatestMacRecord(string latestMac)
        {
            var metadataEntity = new LastStoredMacMetadataEntity
            {
                Code = latestMac
            };

            var table = await tableProvider.GetTable();
            await table.UpsertEntityAsync(metadataEntity, TableUpdateMode.Replace);
        }

        /// <summary>
        /// Uses MAC naming convention to work out which imported MAC is latest in the sequence.
        /// This iterates through all known MACs, and as such is very slow.
        /// Should only be used as a backup, when the last imported snapshot is not usable.  
        /// </summary>
        private async Task<string> CalculateLastMacEntry()
        {
            logger.SendTrace("Calculating last seen MAC from all MAC data. If this is called, last seen metadata has probably been deleted.");
            var table = await tableProvider.GetTable();
            var result = await table.ExecuteQueryAsync<MacEntity>(NonMetaDataFilter);
            var latestMac = result.InOrderOfDefinition().LastOrDefault()?.Code;
            await StoreLatestMacRecord(latestMac);
            return latestMac;
        }

        private async Task<string> FetchLastMacEntryFromMetadata()
        {
            var table = await tableProvider.GetTable();
            var metadataEntity = (await table.GetByPartitionAndRowKey<LastStoredMacMetadataEntity>(
                LastStoredMacMetadataEntity.MetadataPartitionKey,
                LastStoredMacMetadataEntity.LatestMacRowKey
            ));

            return metadataEntity?.Code;
        }

        /// <remarks>
        /// Rather than attempting to delete each entry, just delete the table and re-create it.
        /// This takes around 30 seconds on 'real' Azure, which is still markedly faster than the "DeleteAll" approach for large tables on Azure. (Which can take hours!)
        /// On the local emulator it's instantaneous, so this isn't an issue for local tests, but it is a noticeable impact on the System Tests run in DevOps against real Azure tables.
        /// </remarks>
        public async Task TruncateMacTable()
        {
            // On the provider, so the process-wide "table exists" check is reset with the delete.
            await tableProvider.DeleteAndRecreateTable();
        }

        /// <remarks>
        /// Retain this for reference of how to do it correctly, if nothing else.
        /// </remarks>
        // ReSharper disable once UnusedMember.Local
        private async Task ExplicitlyDeleteAllMacRecords()
        {
            var table = await tableProvider.GetTable();
            var existingMacs =
                await table.ExecuteQueryAsync<MacEntity>(""); // GetAllMacs would A) do unnecessary conversions and B) skip the LastUpdated record

            foreach (var macToDelete in existingMacs)
            {
                // A TableEntities ETag property must be set to "*" to allow overwrites.
                macToDelete.ETag = new ETag("*");

                await table.DeleteEntityAsync(macToDelete);
            }
        }
    }

    internal static class SortingExtension
    {
        /// <summary>
        /// MACs are alphabetical within a character length - any new MACs are appended to the end of the list alphabetically.
        /// Order by length ensure that longer MACs are returned later.
        /// e.g. purely alphabetically, ABC comes before ZX, but as it has fewer character, ZX is actually the earlier MAC
        /// </summary>
        public static IOrderedEnumerable<THasMacCode> InOrderOfDefinition<THasMacCode>(this IEnumerable<THasMacCode> macs)
            where THasMacCode : IHasMacCode
        {
            return macs
                // Note that this is NOT semantically the same as the partition Key! This is an international agreement between biologists about how MAC codes are defined. The PartitionKey is our personal decision about what we think will make a DB query quick!
                .OrderBy(x => x.Code.Length)
                .ThenBy(x => x.Code);
        }
    }
}