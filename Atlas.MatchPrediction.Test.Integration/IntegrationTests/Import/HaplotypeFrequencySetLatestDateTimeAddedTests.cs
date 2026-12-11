using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Atlas.Common.Test.SharedTestHelpers;
using Atlas.MatchPrediction.Data.Models;
using Atlas.MatchPrediction.Data.Repositories;
using Atlas.MatchPrediction.Test.Integration.TestHelpers;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Atlas.MatchPrediction.Test.Integration.IntegrationTests.Import;

/// <summary>
/// Covers the read of the latest <see cref="HaplotypeFrequencySet.DateTimeAdded"/> of the active sets. The database has the sets of
/// other tests, so the sets of this test are later than any of them, and the test deletes them at the end.
/// </summary>
[TestFixture]
internal class HaplotypeFrequencySetLatestDateTimeAddedTests
{
    private static readonly DateTimeOffset LaterThanTheSetsOfOtherTests = new(2100, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private Fixture fixture;
    private IHaplotypeFrequencySetRepository setRepository;
    private IHaplotypeFrequencyInspectionRepository inspectionRepository;
    private List<int> addedSetIds;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        TestStackTraceHelper.CatchAndRethrowWithStackTraceInExceptionMessage(() =>
        {
            var provider = DependencyInjection.DependencyInjection.Provider;
            setRepository = provider.GetService<IHaplotypeFrequencySetRepository>();
            inspectionRepository = provider.GetService<IHaplotypeFrequencyInspectionRepository>();
        });
    }

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        addedSetIds = new List<int>();
    }

    [TearDown]
    public async Task TearDown()
    {
        await inspectionRepository.DeleteSets(addedSetIds);
    }

    [Test]
    public async Task GetLatestActiveSetDateTimeAdded_ReturnsTheDateTimeAddedOfTheLatestActiveSet_NotOfALaterInactiveSet()
    {
        var activeSet = await AddSet(LaterThanTheSetsOfOtherTests);
        await setRepository.ActivateSet(activeSet.Id);
        await AddSet(LaterThanTheSetsOfOtherTests.AddDays(1));

        var latest = await setRepository.GetLatestActiveSetDateTimeAdded();

        latest.Should().Be(activeSet.DateTimeAdded);
    }

    /// <summary>An inactive set with registry and ethnicity codes of its own, so that its activation replaces no set of another test.</summary>
    private async Task<HaplotypeFrequencySet> AddSet(DateTimeOffset dateTimeAdded)
    {
        var set = await setRepository.AddSet(new HaplotypeFrequencySet
        {
            RegistryCode = fixture.Create<string>(),
            EthnicityCode = fixture.Create<string>(),
            PopulationId = fixture.Create<int>(),
            HlaNomenclatureVersion = fixture.Create<string>(),
            Name = fixture.Create<string>(),
            DateTimeAdded = dateTimeAdded
        });

        addedSetIds.Add(set.Id);
        return set;
    }
}
