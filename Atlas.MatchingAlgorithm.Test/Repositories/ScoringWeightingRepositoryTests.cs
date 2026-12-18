using System;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Client.Models.Common.Results;
using Atlas.Client.Models.Search.Results.Matching.PerLocus;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using static EnumStringValues.EnumExtensions;

namespace Atlas.MatchingAlgorithm.Test.Repositories;

[TestFixture]
public class ScoringWeightingRepositoryTests
{
    private Fixture fixture;
    private IScoringWeightingReader reader;
    private ServiceProvider provider;

    /// <summary>
    /// The weights that the reader returns. Each value gets a different weight from AutoFixture, so a test fails if a lookup
    /// returns the weight of another value.
    /// </summary>
    private ScoringWeightingValues weightings;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        weightings = AllWeightings();

        reader = Substitute.For<IScoringWeightingReader>();
        reader.ReadWeightings().Returns(_ => weightings);

        // As in the apps: the repository is a singleton, and the reader is scoped.
        var services = new ServiceCollection();
        services.AddScoped(_ => reader);
        services.AddSingleton<IScoringWeightingRepository, ScoringWeightingRepository>();
        provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [TearDown]
    public void TearDown() => provider.Dispose();

    [Test]
    public void GetGradeWeighting_ReturnsTheWeightReadForEachGrade()
    {
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();

        foreach (var grade in EnumerateValues<MatchGrade>())
        {
            repository.GetGradeWeighting(grade).Should().Be(weightings.GradeWeights[grade.ToString()]);
        }
    }

    [Test]
    public void GetConfidenceWeighting_ReturnsTheWeightReadForEachConfidence()
    {
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();

        foreach (var confidence in EnumerateValues<MatchConfidence>())
        {
            repository.GetConfidenceWeighting(confidence).Should().Be(weightings.ConfidenceWeights[confidence.ToString()]);
        }
    }

    [Test]
    public void GetWeighting_FromManyScopes_ReadsTheWeightingsOnlyOnce()
    {
        for (var i = 0; i < 3; i++)
        {
            using var scope = provider.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IScoringWeightingRepository>();

            repository.GetGradeWeighting(MatchGrade.GDna);
            repository.GetConfidenceWeighting(MatchConfidence.Definite);
        }

        reader.Received(1).ReadWeightings();
    }

    [Test]
    public async Task GetWeighting_WithConcurrentFirstCalls_ReadsTheWeightingsOnlyOnce()
    {
        var calls = Enumerable.Range(0, 20).Select(_ => Task.Run(() =>
        {
            using var scope = provider.CreateScope();
            return scope.ServiceProvider.GetRequiredService<IScoringWeightingRepository>().GetGradeWeighting(MatchGrade.GDna);
        }));

        var results = await Task.WhenAll(calls);

        results.Should().AllBeEquivalentTo(weightings.GradeWeights[nameof(MatchGrade.GDna)]);
        reader.Received(1).ReadWeightings();
    }

    [Test]
    public void GetGradeWeighting_WhenTheGradeIsMissing_Throws()
    {
        weightings = AllWeightings(missingGrade: MatchGrade.PGroup);
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();

        var act = () => repository.GetGradeWeighting(MatchGrade.PGroup);

        act.Should().Throw<Exception>().WithMessage("Weighting for grade PGroup not found in database");
    }

    [Test]
    public void GetConfidenceWeighting_WhenTheConfidenceIsMissing_Throws()
    {
        weightings = AllWeightings(missingConfidence: MatchConfidence.Potential);
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();

        var act = () => repository.GetConfidenceWeighting(MatchConfidence.Potential);

        act.Should().Throw<Exception>().WithMessage("Weighting for confidence Potential not found in database");
    }

    [Test]
    public void GetRepository_AfterTheReadFailed_ReadsAgain()
    {
        reader.ReadWeightings().Returns(_ => throw new InvalidOperationException("transient SQL error"), _ => weightings);

        var firstResolve = () => provider.GetRequiredService<IScoringWeightingRepository>();

        firstResolve.Should().Throw<InvalidOperationException>();
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();
        repository.GetGradeWeighting(MatchGrade.GDna).Should().Be(weightings.GradeWeights[nameof(MatchGrade.GDna)]);
        reader.Received(2).ReadWeightings();
    }

    private ScoringWeightingValues AllWeightings(MatchGrade? missingGrade = null, MatchConfidence? missingConfidence = null)
    {
        var grades = EnumerateValues<MatchGrade>()
            .Where(g => g != missingGrade)
            .ToDictionary(g => g.ToString(), _ => fixture.Create<int>());
        var confidences = EnumerateValues<MatchConfidence>()
            .Where(c => c != missingConfidence)
            .ToDictionary(c => c.ToString(), _ => fixture.Create<int>());
        return new ScoringWeightingValues(grades, confidences);
    }
}
