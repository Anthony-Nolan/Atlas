using Atlas.MatchingAlgorithm.Data.Context;
using Atlas.MatchingAlgorithm.Data.Models.Entities;
using Microsoft.EntityFrameworkCore;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;

/// <summary>
/// Rows of an earlier refresh, one in each table of a transient database that the data deletion stage empties. The test
/// databases are new, so without these rows there would be nothing to delete.
/// </summary>
internal static class LeftoverData
{
    /// <summary>The id of everything in the rows: far above the ids that a refresh of the test gives.</summary>
    private const int LeftoverId = 1_000_000;
    private const string LeftoverName = "leftover";

    /// <returns>The number of rows, and so of tables.</returns>
    public static async Task<int> Seed(SearchAlgorithmContext context)
    {
        context.AddRange(Rows());
        return await context.SaveChangesAsync();
    }

    /// <summary>One row for each table. LeftoverDataTests fails when a table of the database is missing here.</summary>
    public static IReadOnlyList<object> Rows() =>
        [
            new Donor { DonorId = LeftoverId, ExternalDonorCode = LeftoverName, A_1 = "", A_2 = "", B_1 = "", B_2 = "", DRB1_1 = "", DRB1_2 = "" },
            new DonorManagementLog { DonorId = LeftoverId },
            new MatchingHlaAtA { DonorId = LeftoverId },
            new MatchingHlaAtB { DonorId = LeftoverId },
            new MatchingHlaAtC { DonorId = LeftoverId },
            new MatchingHlaAtDqb1 { DonorId = LeftoverId },
            new MatchingHlaAtDrb1 { DonorId = LeftoverId },
            new HlaNamePGroupRelationAtA { HlaNameId = LeftoverId },
            new HlaNamePGroupRelationAtB { HlaNameId = LeftoverId },
            new HlaNamePGroupRelationAtC { HlaNameId = LeftoverId },
            new HlaNamePGroupRelationAtDqb1 { HlaNameId = LeftoverId },
            new HlaNamePGroupRelationAtDrb1 { HlaNameId = LeftoverId },
            new SubjectGenotypeSetValue { HlaTypingKey = LeftoverName, AllowedLociKey = AllowedLociKey.ABDrb1 },
            new DonorSubjectGenotypeSet { DonorId = LeftoverId, AllowedLociKey = AllowedLociKey.ABDrb1 },
            new DonorGenotypePrecomputationRun
            {
                DataRefreshRecordId = LeftoverId,
                HlaNomenclatureVersion = TestData.HlaNomenclatureVersion,
                Status = DonorGenotypePrecomputationRunStatus.Completed,
            },
            new DonorGenotypePrecomputationBatch { RunId = LeftoverId, Status = DonorGenotypePrecomputationBatchStatus.ResultsReceived },
            new DonorGenotypePrecomputationGroup { Id = LeftoverId, RunId = LeftoverId, AllowedLociKey = AllowedLociKey.ABDrb1 },
            new DonorGenotypePrecomputationGroupDonor { GroupId = LeftoverId, DonorId = LeftoverId },
        ];

    /// <summary>The tables that still have their row.</summary>
    public static async Task<IReadOnlyList<string>> TablesWithLeftovers(SearchAlgorithmContext context)
    {
        var hasRow = new Dictionary<string, bool>
        {
            ["Donors"] = await context.Donors.AnyAsync(donor => donor.DonorId == LeftoverId),
            ["DonorManagementLogs"] = await context.DonorManagementLogs.AnyAsync(log => log.DonorId == LeftoverId),
            ["MatchingHlaAtA"] = await context.MatchingHlaAtA.AnyAsync(hla => hla.DonorId == LeftoverId),
            ["MatchingHlaAtB"] = await context.MatchingHlaAtB.AnyAsync(hla => hla.DonorId == LeftoverId),
            ["MatchingHlaAtC"] = await context.MatchingHlaAtC.AnyAsync(hla => hla.DonorId == LeftoverId),
            ["MatchingHlaAtDQB1"] = await context.MatchingHlaAtDqb1.AnyAsync(hla => hla.DonorId == LeftoverId),
            ["MatchingHlaAtDRB1"] = await context.MatchingHlaAtDrb1.AnyAsync(hla => hla.DonorId == LeftoverId),
            ["HlaNamePGroupRelationAtA"] = await context.HlaNamePGroupRelationsAtA.AnyAsync(relation => relation.HlaNameId == LeftoverId),
            ["HlaNamePGroupRelationAtB"] = await context.HlaNamePGroupRelationAtB.AnyAsync(relation => relation.HlaNameId == LeftoverId),
            ["HlaNamePGroupRelationAtC"] = await context.HlaNamePGroupRelationAtC.AnyAsync(relation => relation.HlaNameId == LeftoverId),
            ["HlaNamePGroupRelationAtDQB1"] = await context.HlaNamePGroupRelationAtDqb1.AnyAsync(relation => relation.HlaNameId == LeftoverId),
            ["HlaNamePGroupRelationAtDRB1"] = await context.HlaNamePGroupRelationAtDrb1.AnyAsync(relation => relation.HlaNameId == LeftoverId),
            ["SubjectGenotypeSetValues"] = await context.SubjectGenotypeSetValues.AnyAsync(value => value.HlaTypingKey == LeftoverName),
            ["DonorSubjectGenotypeSets"] = await context.DonorSubjectGenotypeSets.AnyAsync(link => link.DonorId == LeftoverId),
            ["DonorGenotypePrecomputationRuns"] = await context.DonorGenotypePrecomputationRuns.AnyAsync(run => run.DataRefreshRecordId == LeftoverId),
            ["DonorGenotypePrecomputationBatches"] = await context.DonorGenotypePrecomputationBatches.AnyAsync(batch => batch.RunId == LeftoverId),
            ["DonorGenotypePrecomputationGroups"] = await context.DonorGenotypePrecomputationGroups.AnyAsync(group => group.RunId == LeftoverId),
            ["DonorGenotypePrecomputationGroupDonors"] = await context.DonorGenotypePrecomputationGroupDonors.AnyAsync(donor => donor.DonorId == LeftoverId),
        };

        return hasRow.Where(table => table.Value).Select(table => table.Key).ToList();
    }
}
