using Atlas.Common.AzureStorage;

namespace Atlas.MultipleAlleleCodeDictionary.AzureStorage.Models;

/// <summary>
/// Records the last successful MAC import. The import upserts this entity at the end of each successful run, also when the run
/// stored no new MACs. The server sets <see cref="AtlasTableEntityBase.Timestamp"/> at each upsert, so the
/// <see cref="AtlasTableEntityBase.Timestamp"/> shows the end of the last successful import.
/// </summary>
internal class LastSuccessfulMacImportMetadataEntity : AtlasTableEntityBase
{
    public const string LastSuccessfulImportRowKey = "LastSuccessfulImport";

    public LastSuccessfulMacImportMetadataEntity()
    {
        PartitionKey = LastStoredMacMetadataEntity.MetadataPartitionKey;
        RowKey = LastSuccessfulImportRowKey;
    }
}
