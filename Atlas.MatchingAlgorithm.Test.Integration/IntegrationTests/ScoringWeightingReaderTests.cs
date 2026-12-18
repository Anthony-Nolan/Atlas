using System.Linq;
using Atlas.MatchingAlgorithm.Data.Persistent.Context;
using Atlas.MatchingAlgorithm.Data.Persistent.Models.ScoringWeightings;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Integration.IntegrationTests;

/// <summary>
/// ATL-198: the reader returns the weight of each row of the weighting tables, by name. Against a real database, because
/// every seeded weight is 0, so no other test fails when the reader reads the wrong column or the wrong table.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ScoringWeightingReaderTests
{
    private IServiceScope scope;
    private SearchAlgorithmPersistentContext context;

    [SetUp]
    public void SetUp()
    {
        scope = DependencyInjection.DependencyInjection.Provider.CreateScope();
        context = scope.ServiceProvider.GetRequiredService<SearchAlgorithmPersistentContext>();
    }

    [TearDown]
    public void TearDown()
    {
        // Other tests expect the seeded weights.
        context.GradeWeightings.ExecuteUpdate(s => s.SetProperty(w => w.Weight, ScoringWeighting.DefaultWeight));
        context.ConfidenceWeightings.ExecuteUpdate(s => s.SetProperty(w => w.Weight, ScoringWeighting.DefaultWeight));
        scope.Dispose();
    }

    [Test]
    public void ReadWeightings_ReturnsTheWeightOfEachRowByName()
    {
        // A different weight for each row, not equal to its Id, and different between the two tables.
        context.GradeWeightings.ExecuteUpdate(s => s.SetProperty(w => w.Weight, w => w.Id * 100));
        context.ConfidenceWeightings.ExecuteUpdate(s => s.SetProperty(w => w.Weight, w => w.Id * 100 + 50));
        var expectedGrades = context.GradeWeightings.AsNoTracking().ToDictionary(w => w.Name, w => w.Id * 100);
        var expectedConfidences = context.ConfidenceWeightings.AsNoTracking().ToDictionary(w => w.Name, w => w.Id * 100 + 50);

        var weightings = scope.ServiceProvider.GetRequiredService<IScoringWeightingReader>().ReadWeightings();

        expectedGrades.Should().NotBeEmpty();
        expectedConfidences.Should().NotBeEmpty();
        weightings.GradeWeights.Should().BeEquivalentTo(expectedGrades);
        weightings.ConfidenceWeights.Should().BeEquivalentTo(expectedConfidences);
    }
}
