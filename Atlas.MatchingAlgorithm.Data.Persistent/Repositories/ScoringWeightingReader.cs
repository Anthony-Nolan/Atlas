using System.Collections.Generic;
using System.Linq;
using Atlas.MatchingAlgorithm.Data.Persistent.Context;
using Atlas.MatchingAlgorithm.Data.Persistent.Models.ScoringWeightings;
using Microsoft.EntityFrameworkCore;

namespace Atlas.MatchingAlgorithm.Data.Persistent.Repositories;

/// <param name="GradeWeights">Weight by <see cref="ScoringWeighting.Name"/>, which is the name of a MatchGrade value.</param>
/// <param name="ConfidenceWeights">Weight by <see cref="ScoringWeighting.Name"/>, which is the name of a MatchConfidence value.</param>
public record ScoringWeightingValues(
    IReadOnlyDictionary<string, int> GradeWeights,
    IReadOnlyDictionary<string, int> ConfidenceWeights);

/// <summary>
/// Reads the grade and confidence weightings from SQL. Scoped, as it uses <see cref="SearchAlgorithmPersistentContext"/>.
/// Use <see cref="IScoringWeightingRepository"/> to get a weighting: it calls this once per process.
/// </summary>
public interface IScoringWeightingReader
{
    ScoringWeightingValues ReadWeightings();
}

public class ScoringWeightingReader(SearchAlgorithmPersistentContext context) : IScoringWeightingReader
{
    public ScoringWeightingValues ReadWeightings()
    {
        // The Name columns have unique indexes, so ToDictionary cannot hit a duplicate key.
        var gradeWeights = context.GradeWeightings.AsNoTracking().ToDictionary(w => w.Name, w => w.Weight);
        var confidenceWeights = context.ConfidenceWeightings.AsNoTracking().ToDictionary(w => w.Name, w => w.Weight);
        return new ScoringWeightingValues(gradeWeights, confidenceWeights);
    }
}
