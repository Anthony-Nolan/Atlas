using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.HlaMetadataDictionary.ExternalInterface;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using Atlas.MatchPrediction.Data.Repositories;
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface;

namespace Atlas.Functions.Services.DataState;

internal static class AtlasDataStateEvent
{
    internal const string Name = "Atlas data state";
}

internal interface IAtlasDataStateReporter
{
    /// <summary>
    /// Sends the <see cref="AtlasDataStateEvent.Name"/> custom event with the state of the reference data of Atlas:
    /// <list type="bullet">
    /// <item><c>ActiveDatabase</c> (<c>A</c> or <c>B</c>), <c>DataRefreshRecordId</c>, <c>HlaNomenclatureVersion</c> and
    /// <c>LastSuccessfulDataRefreshUtc</c>, from the record of the last successful data refresh;</item>
    /// <item><c>LatestPublishedHlaNomenclatureVersion</c>, the latest stable IMGT/HLA version;</item>
    /// <item><c>LastSuccessfulMacImportUtc</c>, the end of the last successful MAC import;</item>
    /// <item><c>LastHaplotypeFrequencySetImportUtc</c>, the start of the import of the newest active haplotype frequency set.</item>
    /// </list>
    /// A value that does not exist is left out. The event has no patient information.
    /// </summary>
    /// <remarks>
    /// A failed read of the latest published version is logged as a warning, and the event is sent without it. A failed read of
    /// a data store of Atlas fails the call, and no event is sent.
    /// </remarks>
    Task SendDataState();
}

internal class AtlasDataStateReporter : IAtlasDataStateReporter
{
    private readonly IDataRefreshHistoryRepository dataRefreshHistoryRepository;
    private readonly IMacImporter macImporter;
    private readonly IHaplotypeFrequencySetRepository haplotypeFrequencySetRepository;
    private readonly IHlaMetadataDictionaryFactory hlaMetadataDictionaryFactory;
    private readonly IAtlasLogger logger;

    public AtlasDataStateReporter(
        IDataRefreshHistoryRepository dataRefreshHistoryRepository,
        IMacImporter macImporter,
        IHaplotypeFrequencySetRepository haplotypeFrequencySetRepository,
        IHlaMetadataDictionaryFactory hlaMetadataDictionaryFactory,
        IAtlasLogger logger)
    {
        this.dataRefreshHistoryRepository = dataRefreshHistoryRepository;
        this.macImporter = macImporter;
        this.haplotypeFrequencySetRepository = haplotypeFrequencySetRepository;
        this.hlaMetadataDictionaryFactory = hlaMetadataDictionaryFactory;
        this.logger = logger;
    }

    public async Task SendDataState()
    {
        var props = new Dictionary<string, string>();

        var record = await dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync();
        if (record != null)
        {
            AddRefreshRecordProperties(props, record);
        }

        var lastSuccessfulMacImport = await macImporter.GetLastSuccessfulImportTime();
        if (lastSuccessfulMacImport.HasValue)
        {
            props["LastSuccessfulMacImportUtc"] = FormatUtc(lastSuccessfulMacImport.Value.UtcDateTime);
        }

        var lastHaplotypeFrequencySetImport = await haplotypeFrequencySetRepository.GetLatestActiveSetDateTimeAdded();
        if (lastHaplotypeFrequencySetImport.HasValue)
        {
            props["LastHaplotypeFrequencySetImportUtc"] = FormatUtc(lastHaplotypeFrequencySetImport.Value.UtcDateTime);
        }

        // The dictionary needs a version. Before the first successful refresh of an installation there is none, and the event
        // leaves the latest version out.
        if (!string.IsNullOrEmpty(record?.HlaNomenclatureVersion))
        {
            AddLatestPublishedHlaNomenclatureVersion(props, record.HlaNomenclatureVersion);
        }

        logger.SendEvent(AtlasDataStateEvent.Name, LogLevel.Info, props);
    }

    private static void AddRefreshRecordProperties(Dictionary<string, string> props, DataRefreshRecord record)
    {
        props["ActiveDatabase"] = ShortDatabaseName(record.Database);
        props["DataRefreshRecordId"] = record.Id.ToString(CultureInfo.InvariantCulture);

        if (!string.IsNullOrEmpty(record.HlaNomenclatureVersion))
        {
            props["HlaNomenclatureVersion"] = record.HlaNomenclatureVersion;
        }

        // A successful record always has its end time. SQL returns the time with no kind.
        props["LastSuccessfulDataRefreshUtc"] = FormatUtc(DateTime.SpecifyKind(record.RefreshEndUtc.Value, DateTimeKind.Utc));
    }

    private void AddLatestPublishedHlaNomenclatureVersion(Dictionary<string, string> props, string activeHlaNomenclatureVersion)
    {
        try
        {
            props["LatestPublishedHlaNomenclatureVersion"] = hlaMetadataDictionaryFactory
                .BuildDictionary(activeHlaNomenclatureVersion)
                .GetLatestStableHlaNomenclatureVersion();
        }
        catch (Exception e)
        {
            // The version comes from an external source, which must not stop the event of the state that Atlas holds itself.
            logger.SendException(e, LogLevel.Warn);
        }
    }

    private static string ShortDatabaseName(string database) => database switch
    {
        nameof(TransientDatabase.DatabaseA) => "A",
        nameof(TransientDatabase.DatabaseB) => "B",
        _ => database
    };

    private static string FormatUtc(DateTime utcTime) => utcTime.ToString("O", CultureInfo.InvariantCulture);
}
