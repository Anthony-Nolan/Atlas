using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ApprovalTests;
using ApprovalTests.Namers;
using ApprovalTests.Reporters;
using ApprovalTests.Reporters.TestFrameworks;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Test.SharedTestHelpers;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata.ScoringMetadata;
using Atlas.HlaMetadataDictionary.Services.DataRetrieval;
using Atlas.HlaMetadataDictionary.Test.IntegrationTests.TestHelpers.FileBackedStorageStubs;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Atlas.HlaMetadataDictionary.Test.IntegrationTests.Tests;

/// <summary>
/// The full scoring lookup result of a fixed set of names, in each category that scoring meets. Order and counts are
/// part of the result: grading compares some of these collections in order.
/// </summary>
/// <remarks>
/// Fixture relies on a file-backed HlaMetadataDictionary - the approved files change if the underlying data changes.
/// </remarks>
[TestFixture]
[UseReporter(typeof(NUnit4Reporter))]
[UseApprovalSubdirectory("Approvals")]
internal class HlaScoringMetadataSnapshotTests
{
    private static readonly (Locus Locus, string Name)[] Names =
    {
        // Alleles: four, three and two fields
        (Locus.A, "01:01:01:01"),
        (Locus.A, "02:01:02"),
        (Locus.A, "01:01"),
        (Locus.A, "01:03"),
        // A name with no scoring row of its own: the lookup goes through its current allele name
        (Locus.A, "02:02:01"),
        // Null alleles, and a two-field name that expands only to null alleles
        (Locus.A, "01:04:01:01N"),
        (Locus.A, "01:11N"),
        (Locus.A, "01:04"),
        (Locus.Dpb1, "01:01:01:01"),
        // MACs (see LargeMacDictionary.csv)
        (Locus.A, "01:XYZ"),
        (Locus.A, "01:ZZZ"),
        (Locus.A, "01:NUL"),
        (Locus.A, "02:AB"),
        // Allele strings of names and of subtypes
        (Locus.A, "01:133/01:158"),
        (Locus.A, "01:133/158"),
        (Locus.A, "01:133/01:158/01:04:01:01N"),
        (Locus.A, "02:01/02"),
        // P, G and small g groups
        (Locus.A, "01:09P"),
        (Locus.A, "01:01:01G"),
        (Locus.A, "01:01g"),
        // XX code and serologies
        (Locus.A, "01:XX"),
        (Locus.A, "2"),
        (Locus.B, "82"),
        // A name with no data
        (Locus.A, "99:99"),
    };

    private IHlaScoringMetadataService metadataService;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        TestStackTraceHelper.CatchAndRethrowWithStackTraceInExceptionMessage(() =>
        {
            metadataService = DependencyInjection.DependencyInjection.Provider.GetService<IHlaScoringMetadataService>();
        });
    }

    [Test]
    public async Task GetHlaMetadata_AtOlderVersion_GivesApprovedResults()
    {
        Approvals.Verify(await Snapshot(FileBackedHlaMetadataRepositoryBaseReader.OlderTestHlaVersion));
    }

    [Test]
    public async Task GetHlaMetadata_AtNewerVersion_GivesApprovedResults()
    {
        Approvals.Verify(await Snapshot(FileBackedHlaMetadataRepositoryBaseReader.NewerTestsHlaVersion));
    }

    private async Task<string> Snapshot(string hlaNomenclatureVersion)
    {
        var snapshot = new StringBuilder();
        foreach (var (locus, name) in Names)
        {
            var (wasFound, metadata) = await metadataService.TryGetHlaMetadata(locus, name, hlaNomenclatureVersion);

            snapshot.AppendLine($"=== {locus} {name} ===");
            snapshot.AppendLine(wasFound ? SerialiseResult(metadata) : "Not found");
        }

        return snapshot.ToString();
    }

    /// <summary>
    /// The stored shape of the scoring info, and also what the interface gives to callers: some types compute these
    /// collections and leave them out of the stored shape.
    /// </summary>
    private static string SerialiseResult(IHlaScoringMetadata metadata)
    {
        var info = metadata.HlaScoringInfo;
        var result = new
        {
            metadata.Locus,
            metadata.LookupName,
            metadata.TypingMethod,
            InfoType = info.GetType().Name,
            Info = info,
            MatchingPGroups = info.MatchingPGroups.ToList(),
            MatchingGGroups = info.MatchingGGroups.ToList(),
            MatchingSerologies = info.MatchingSerologies.ToList(),
        };

        return JsonConvert.SerializeObject(result, Formatting.Indented);
    }
}
