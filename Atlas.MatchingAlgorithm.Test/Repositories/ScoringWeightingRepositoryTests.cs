using System;
using System.Collections.Generic;
using System.Linq;
using Atlas.Client.Models.Common.Results;
using Atlas.Client.Models.Search.Results.Matching.PerLocus;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using static EnumStringValues.EnumExtensions;

namespace Atlas.MatchingAlgorithm.Test.Repositories;

[TestFixture]
public class ScoringWeightingRepositoryTests
{
    private IScoringWeightingReader reader;
    private ServiceProvider provider;

    [SetUp]
    public void SetUp()
    {
        reader = Substitute.For<IScoringWeightingReader>();
        reader.ReadWeightings().Returns(AllWeightings());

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

        foreach (var (grade, index) in EnumerateValues<MatchGrade>().Select((g, i) => (g, i)))
        {
            repository.GetGradeWeighting(grade).Should().Be(GradeWeight(index));
        }
    }

    [Test]
    public void GetConfidenceWeighting_ReturnsTheWeightReadForEachConfidence()
    {
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();

        foreach (var (confidence, index) in EnumerateValues<MatchConfidence>().Select((c, i) => (c, i)))
        {
            repository.GetConfidenceWeighting(confidence).Should().Be(ConfidenceWeight(index));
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
    public void Constructor_DoesNotReadTheWeightings()
    {
        provider.GetRequiredService<IScoringWeightingRepository>();

        reader.DidNotReceive().ReadWeightings();
    }

    [Test]
    public void GetGradeWeighting_WhenTheGradeIsMissing_Throws()
    {
        reader.ReadWeightings().Returns(AllWeightings(missingGrade: MatchGrade.PGroup));
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();

        repository.Invoking(r => r.GetGradeWeighting(MatchGrade.PGroup))
            .Should().Throw<Exception>().WithMessage("Weighting for grade PGroup not found in database");
    }

    [Test]
    public void GetConfidenceWeighting_WhenTheConfidenceIsMissing_Throws()
    {
        reader.ReadWeightings().Returns(AllWeightings(missingConfidence: MatchConfidence.Potential));
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();

        repository.Invoking(r => r.GetConfidenceWeighting(MatchConfidence.Potential))
            .Should().Throw<Exception>().WithMessage("Weighting for confidence Potential not found in database");
    }

    [Test]
    public void GetGradeWeighting_AfterTheReadFailed_ReadsAgain()
    {
        reader.ReadWeightings().Returns(_ => throw new InvalidOperationException("transient SQL error"), _ => AllWeightings());
        var repository = provider.GetRequiredService<IScoringWeightingRepository>();

        repository.Invoking(r => r.GetGradeWeighting(MatchGrade.GDna)).Should().Throw<InvalidOperationException>();
        repository.GetGradeWeighting(MatchGrade.GDna).Should().Be(GradeWeight(EnumerateValues<MatchGrade>().ToList().IndexOf(MatchGrade.GDna)));

        reader.Received(2).ReadWeightings();
    }

    // Different weights for every value, so a test fails if a lookup returns the weight of another value.
    private static int GradeWeight(int index) => 100 + index;
    private static int ConfidenceWeight(int index) => 200 + index;

    private static ScoringWeightingValues AllWeightings(MatchGrade? missingGrade = null, MatchConfidence? missingConfidence = null)
    {
        var grades = EnumerateValues<MatchGrade>()
            .Select((g, i) => (g, i))
            .Where(x => x.g != missingGrade)
            .ToDictionary(x => x.g.ToString(), x => GradeWeight(x.i));
        var confidences = EnumerateValues<MatchConfidence>()
            .Select((c, i) => (c, i))
            .Where(x => x.c != missingConfidence)
            .ToDictionary(x => x.c.ToString(), x => ConfidenceWeight(x.i));
        return new ScoringWeightingValues(grades, confidences);
    }
}
