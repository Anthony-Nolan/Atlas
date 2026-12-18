using System;
using Atlas.Client.Models.Common.Results;
using Atlas.Client.Models.Search.Results.Matching.PerLocus;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.MatchingAlgorithm.Data.Persistent.Repositories;

public interface IScoringWeightingRepository
{
    int GetGradeWeighting(MatchGrade matchGrade);
    int GetConfidenceWeighting(MatchConfidence matchConfidence);
}

/// <summary>
/// Reads the grade and confidence weightings from SQL once per process, and keeps them. Register it as a singleton.
/// An installation can change the weightings with SQL. A running process keeps the values that it read: after a change,
/// restart the Matching Algorithm and Repeat Search functions apps.
/// </summary>
public class ScoringWeightingRepository : IScoringWeightingRepository
{
    private readonly ScoringWeightingValues weightings;

    /// <remarks>
    /// The container builds a singleton one time, under a lock, so the weightings are read exactly once. When the read fails
    /// (e.g. a transient SQL error), the constructor throws, the container does not keep the instance, and the next request
    /// that needs it reads again. The request that hit the failure fails as a whole, as it did before the singleton.
    /// SearchAlgorithmPersistentContext is scoped, so the singleton reads through the reader in a scope of its own.
    /// </remarks>
    public ScoringWeightingRepository(IServiceScopeFactory scopeFactory)
    {
        using var scope = scopeFactory.CreateScope();
        weightings = scope.ServiceProvider.GetRequiredService<IScoringWeightingReader>().ReadWeightings();
    }

    public int GetGradeWeighting(MatchGrade matchGrade)
    {
        if (!weightings.GradeWeights.TryGetValue(matchGrade.ToString(), out var weight))
        {
            throw new Exception($"Weighting for grade {matchGrade} not found in database");
        }
        return weight;
    }

    public int GetConfidenceWeighting(MatchConfidence matchConfidence)
    {
        if (!weightings.ConfidenceWeights.TryGetValue(matchConfidence.ToString(), out var weight))
        {
            throw new Exception($"Weighting for confidence {matchConfidence} not found in database");
        }
        return weight;
    }
}
