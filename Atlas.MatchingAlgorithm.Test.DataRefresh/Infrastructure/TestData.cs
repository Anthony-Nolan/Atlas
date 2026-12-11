using System.Text;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Caching;
using Atlas.Common.Notifications;
using Atlas.Common.Public.Models.MatchPrediction;
using Atlas.Common.Utils.Extensions;
using Atlas.DonorImport.Data.Models;
using Atlas.DonorImport.Data.Repositories;
using Atlas.HlaMetadataDictionary.ExternalInterface.Settings;
using Atlas.HlaMetadataDictionary.Test.IntegrationTests.DependencyInjection;
using Atlas.HlaMetadataDictionary.Test.IntegrationTests.TestHelpers.FileBackedStorageStubs;
using Atlas.MatchPrediction.ExternalInterface.DependencyInjection;
using Atlas.MatchPrediction.ExternalInterface.Settings;
using Atlas.MatchPrediction.Models;
using Atlas.MatchPrediction.Models.FileSchema;
using Atlas.MatchPrediction.Services.HaplotypeFrequencies;
using Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;
using Atlas.MultipleAlleleCodeDictionary.Settings;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using static Atlas.Common.Utils.Extensions.DependencyInjectionUtils;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;

/// <summary>
/// The data a refresh reads: donors in the donor store, and a global haplotype frequency set for the precomputation.
/// The typings use two haplotypes that the frequency set holds, in all combinations, so every donor is represented.
/// All HLA is valid at HLA nomenclature version 3330, the version of the file-backed dictionary.
/// <para>
/// A and B are typed at the first field only (XX codes), as many real donors are: the precomputation stores only the
/// genotype sets of typings that are ambiguous at small g group level, and a search imputes the others itself.
/// </para>
/// </summary>
internal static class TestData
{
    public const string HlaNomenclatureVersion = FileBackedHlaMetadataRepositoryBaseReader.OlderTestHlaVersion;

    private const string RegistryCode = "IN-PROCESS";
    private const string EthnicityCode = "UNK";
    private const string UpdateFile = "in-process-test-seed";

    private static readonly Haplotype[] Haplotypes =
    [
        new("01:XX", "08:XX", "07:01", "02:01", "03:01", "01:01:01G", "08:01:01G", "07:01:01G", "02:01:01G", "03:01:01G"),
        new("02:XX", "07:XX", "07:02", "06:02", "15:01", "02:01:01G", "07:02:01G", "07:02:01G", "06:02:01G", "15:01:01G"),
    ];

    private static readonly decimal[] HaplotypeFrequencies = [0.6m, 0.4m];

    public static async Task SeedDonors(string donorConnection, int count)
    {
        var donors = Enumerable.Range(1, count).Select(index =>
        {
            // Each donor gets one of the three typings: (1,1), (1,2) or (2,2).
            var first = Haplotypes[index % 3 == 2 ? 1 : 0];
            var second = Haplotypes[index % 3 == 0 ? 0 : 1];
            var donor = new Donor
            {
                ExternalDonorCode = $"in-process-{index}",
                UpdateFile = UpdateFile,
                LastUpdated = DateTimeOffset.UtcNow,
                DonorType = DatabaseDonorType.Adult,
                EthnicityCode = EthnicityCode,
                RegistryCode = RegistryCode,
                A_1 = first.A, A_2 = second.A,
                B_1 = first.B, B_2 = second.B,
                C_1 = first.C, C_2 = second.C,
                DQB1_1 = first.Dqb1, DQB1_2 = second.Dqb1,
                DRB1_1 = first.Drb1, DRB1_2 = second.Drb1,
            };
            donor.Hash = donor.CalculateHash();
            return donor;
        }).ToList();

        await new DonorImportRepository(donorConnection).InsertDonorBatch(donors);
    }

    /// <summary>
    /// Imports the global frequency set with the import service of match prediction, as a support engineer would with
    /// a file. The service reports a failure as an alert, not an exception, so the set is read back.
    /// </summary>
    public static async Task SeedFrequencySet(IReadOnlyDictionary<string, string> appSettings, string telemetryPath)
    {
        // As the Data Refresh app reads them: its template, then the settings of the test.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(DataRefreshFunctionsHost.TemplateSettings())
            .AddInMemoryCollection(appSettings)
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddSingleton<ITelemetryChannel>(new TelemetryFileChannel(telemetryPath, "Seed"));
        services.RegisterAsOptions<ApplicationInsightsSettings>("ApplicationInsights");
        services.RegisterAsOptions<AzureStorageSettings>("AzureStorage");
        services.RegisterAsOptions<DistributedCacheSettings>("DistributedCache");
        services.RegisterAsOptions<GenotypeImputationSettings>("GenotypeImputation");
        services.RegisterAsValidatedOptions<HaplotypeFrequencySetCacheSettings>("HaplotypeFrequencySetCache");
        services.RegisterAsOptions<HlaMetadataDictionarySettings>("HlaMetadataDictionary");
        services.RegisterAsOptions<MacDictionarySettings>("MacDictionary");
        services.RegisterAsOptions<NotificationsServiceBusSettings>("NotificationsServiceBus");
        services.RegisterMatchPredictionAlgorithm(
            OptionsReaderFor<ApplicationInsightsSettings>(),
            OptionsReaderFor<HlaMetadataDictionarySettings>(),
            OptionsReaderFor<MacDictionarySettings>(),
            OptionsReaderFor<NotificationsServiceBusSettings>(),
            OptionsReaderFor<AzureStorageSettings>(),
            OptionsReaderFor<GenotypeImputationSettings>(),
            ConnectionStringReader("MatchPredictionSql"));
        services.RegisterDistributedCacheTypes(OptionsReaderFor<DistributedCacheSettings>());
        services.RegisterFileBasedHlaMetadataDictionaryForTesting(
            OptionsReaderFor<ApplicationInsightsSettings>(),
            OptionsReaderFor<MacDictionarySettings>());

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var frequencyService = scope.ServiceProvider.GetRequiredService<IHaplotypeFrequencyService>();

        var contents = new FrequencySetFileSchema
        {
            HlaNomenclatureVersion = HlaNomenclatureVersion,
            PopulationId = 1,
            TypingCategory = ImportTypingCategory.LargeGGroup,
            Frequencies = Haplotypes.Select((haplotype, index) => new FrequencyRecord
            {
                A = haplotype.GGroupA,
                B = haplotype.GGroupB,
                C = haplotype.GGroupC,
                Dqb1 = haplotype.GGroupDqb1,
                Drb1 = haplotype.GGroupDrb1,
                Frequency = HaplotypeFrequencies[index],
            }).ToList(),
        };

        using var file = new FrequencySetFile
        {
            FileName = "in-process-global.json",
            Contents = new MemoryStream(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(contents))),
            UploadedDateTime = DateTimeOffset.UtcNow,
        };
        await frequencyService.ImportFrequencySet(file);

        var set = await frequencyService.GetSingleHaplotypeFrequencySet(new FrequencySetMetadata());
        if (set == null || set.Name != file.FileName)
        {
            throw new InvalidOperationException(
                $"The frequency set was not imported. See the telemetry of the seed: {telemetryPath}.");
        }
    }

    private sealed record Haplotype(
        string A, string B, string C, string Dqb1, string Drb1,
        string GGroupA, string GGroupB, string GGroupC, string GGroupDqb1, string GGroupDrb1);
}
