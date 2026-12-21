using System;
using System.Linq;
using System.Threading;
using Atlas.Client.Models.Common.Results;
using Atlas.Client.Models.Search.Results.Matching.PerLocus;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders;
using Atlas.MatchingAlgorithm.Services.Search.Scoring;
using Atlas.MatchingAlgorithm.Settings;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.Search.Scoring;

[TestFixture]
public class ScoringCacheTests
{
    private Fixture fixture;
    private IActiveHlaNomenclatureVersionAccessor versionAccessor;
    private DateTimeOffset now;
    private ISystemClock clock;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();

        versionAccessor = Substitute.For<IActiveHlaNomenclatureVersionAccessor>();
        versionAccessor.GetActiveHlaNomenclatureVersion().Returns(fixture.Create<string>());

        // Starts at the real time: LazyCache can set the expiry of an entry from the real clock.
        now = DateTimeOffset.UtcNow;
        clock = Substitute.For<ISystemClock>();
        clock.UtcNow.Returns(_ => now);
    }

    private (ScoringCacheProvider Provider, IScoringCache Cache) Build(int maximumEntries)
    {
        var provider = new ScoringCacheProvider(maximumEntries, clock);
        return (provider, new ScoringCache(provider, versionAccessor));
    }

    [Test]
    public void GetOrAdd_PastTheEntryLimit_ReturnsTheCalculatedResults()
    {
        const int limit = 10;
        var (provider, cache) = Build(limit);
        var locus = fixture.Create<Locus>();
        var patientName = fixture.Create<string>();
        var expectedGrades = fixture.CreateMany<string>(50).ToDictionary(name => name, _ => fixture.Create<MatchGrade>());

        var calculations = 0;
        MatchGrade CalculateGrade(string donorName)
        {
            calculations++;
            return expectedGrades[donorName];
        }

        foreach (var donorName in expectedGrades.Keys)
        {
            cache.GetOrAddMatchGrade(locus, patientName, donorName, _ => CalculateGrade(donorName))
                .Should().Be(expectedGrades[donorName]);
        }

        provider.Count.Should().BeLessThanOrEqualTo(limit);

        calculations = 0;
        foreach (var donorName in expectedGrades.Keys)
        {
            cache.GetOrAddMatchGrade(locus, patientName, donorName, _ => CalculateGrade(donorName))
                .Should().Be(expectedGrades[donorName]);
        }

        provider.Count.Should().BeLessThanOrEqualTo(limit);
        calculations.Should().BeGreaterThanOrEqualTo(expectedGrades.Count - limit, "only the entries in the cache can be read from it");
    }

    [Test]
    public void GetOrAdd_PastTheEntryLimit_RemovesEntriesInTheBackground()
    {
        // The compaction removes a whole number of entries, so 5 % of the limit must be one entry or more.
        const int limit = 100;
        var (provider, cache) = Build(limit);
        var locus = fixture.Create<Locus>();
        var patientName = fixture.Create<string>();

        foreach (var donorName in fixture.CreateMany<string>(limit + 1))
        {
            cache.GetOrAddMatchGrade(locus, patientName, donorName, _ => fixture.Create<MatchGrade>());
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (provider.Count >= limit && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(TimeSpan.FromMilliseconds(50));
        }

        provider.Count.Should().BeLessThan(limit);
    }

    [Test]
    public void GetOrAdd_ForEachKind_IsCachedInTheLimitedCache()
    {
        var (_, cache) = Build(ScoringCacheSettings.DefaultMaximumEntries);
        var locus = fixture.Create<Locus>();
        var patientName = fixture.Create<string>();
        var donorName = fixture.Create<string>();
        var grade = fixture.Create<MatchGrade>();
        var confidence = fixture.Create<MatchConfidence>();
        var isAntigenMatch = fixture.Create<bool?>();
        var gradeCalculations = 0;
        var confidenceCalculations = 0;
        var antigenMatchCalculations = 0;

        var act = () =>
        {
            for (var i = 0; i < 2; i++)
            {
                cache.GetOrAddMatchGrade(locus, patientName, donorName, _ => { gradeCalculations++; return grade; });
                cache.GetOrAddMatchConfidence(locus, patientName, donorName, _ => { confidenceCalculations++; return confidence; });
                cache.GetOrAddIsAntigenMatch(locus, patientName, donorName, _ => { antigenMatchCalculations++; return isAntigenMatch; });
            }
        };

        act.Should().NotThrow();
        gradeCalculations.Should().Be(1);
        confidenceCalculations.Should().Be(1);
        antigenMatchCalculations.Should().Be(1);
    }

    [Test]
    public void GetOrAdd_AfterOneDay_CalculatesAgain()
    {
        var calculations = AddMoveTheClockAndAddAgain(
            // From the real time at the move, not from the start: LazyCache can set the expiry from the real clock when the
            // calculation ends.
            () => DateTimeOffset.UtcNow + TimeSpan.FromDays(1) + TimeSpan.FromSeconds(1));

        calculations.Should().Be(2);
    }

    [Test]
    public void GetOrAdd_BeforeOneDay_UsesTheCachedValue()
    {
        var start = now;

        var calculations = AddMoveTheClockAndAddAgain(() => start + TimeSpan.FromDays(1) - TimeSpan.FromSeconds(1));

        calculations.Should().Be(1);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Constructor_WithALimitBelowOne_Throws(int maximumEntries)
    {
        var act = () => new ScoringCacheProvider(maximumEntries);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <returns>The number of calculations.</returns>
    private int AddMoveTheClockAndAddAgain(Func<DateTimeOffset> newTime)
    {
        var (_, cache) = Build(fixture.Create<int>());
        var locus = fixture.Create<Locus>();
        var patientName = fixture.Create<string>();
        var donorName = fixture.Create<string>();
        var calculations = 0;
        MatchGrade CalculateGrade(ICacheEntry _)
        {
            calculations++;
            return fixture.Create<MatchGrade>();
        }

        cache.GetOrAddMatchGrade(locus, patientName, donorName, CalculateGrade);
        now = newTime();
        cache.GetOrAddMatchGrade(locus, patientName, donorName, CalculateGrade);

        return calculations;
    }
}
