using System;
using System.Threading;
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
/// Reads the grade and confidence weightings from SQL once per process, and keeps them.
/// The weightings only change through migrations, so a restart picks up any change.
/// Register it as a singleton.
/// </summary>
public class ScoringWeightingRepository : IScoringWeightingRepository
{
    // PublicationOnly does not cache an exception, so a failed read (e.g. a transient SQL error) is tried again on the next call.
    // Two threads may both read on the first call. That is fine: the read is small and both get the same values.
    private readonly Lazy<ScoringWeightingValues> weightings;

    // SearchAlgorithmPersistentContext is scoped, so a singleton cannot take it, or the reader, in its constructor.
    public ScoringWeightingRepository(IServiceScopeFactory scopeFactory)
    {
        weightings = new Lazy<ScoringWeightingValues>(() => ReadWeightings(scopeFactory), LazyThreadSafetyMode.PublicationOnly);
    }

    public int GetGradeWeighting(MatchGrade matchGrade)
    {
        if (!weightings.Value.GradeWeights.TryGetValue(matchGrade.ToString(), out var weight))
        {
            throw new Exception($"Weighting for grade {matchGrade} not found in database");
        }
        return weight;
    }

    public int GetConfidenceWeighting(MatchConfidence matchConfidence)
    {
        if (!weightings.Value.ConfidenceWeights.TryGetValue(matchConfidence.ToString(), out var weight))
        {
            throw new Exception($"Weighting for confidence {matchConfidence} not found in database");
        }
        return weight;
    }

    private static ScoringWeightingValues ReadWeightings(IServiceScopeFactory scopeFactory)
    {
        using var scope = scopeFactory.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IScoringWeightingReader>().ReadWeightings();
    }
}
