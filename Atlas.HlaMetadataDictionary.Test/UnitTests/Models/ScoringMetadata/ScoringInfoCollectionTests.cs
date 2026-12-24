using System;
using System.Collections.Generic;
using System.Linq;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.HLATypings;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata.ScoringMetadata;
using AutoFixture;
using AwesomeAssertions;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Atlas.HlaMetadataDictionary.Test.UnitTests.Models.ScoringMetadata;

/// <summary>
/// Scoring info objects are shared between cache entries, so no caller may change their collections: not through the
/// list that an object was made from, and not through a cast.
/// </summary>
[TestFixture]
internal class ScoringInfoCollectionTests
{
    private Fixture fixture;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
    }

    #region SingleAlleleScoringInfo

    [Test]
    public void SingleAlleleScoringInfo_WhenInputListChanges_KeepsItsCollections()
    {
        var serologies = Serologies();
        var expectedSerologies = serologies.ToList();
        var info = SingleAllele(serologies);

        serologies.Clear();

        info.MatchingSerologies.Should().Equal(expectedSerologies);
    }

    [Test]
    public void SingleAlleleScoringInfo_CollectionsAreReadOnly()
    {
        var info = SingleAllele(Serologies());

        ShouldBeReadOnly(info.MatchingSerologies, Serology());
    }

    [Test]
    public void SingleAlleleScoringInfo_WhenMadeByJsonDeserialisation_CollectionsAreReadOnly()
    {
        var info = RoundTrip(SingleAllele(Serologies()));

        ShouldBeReadOnly(info.MatchingSerologies, Serology());
    }

    /// <summary>
    /// The hash code comes from the collection object, so a shared empty collection would let a set operation merge
    /// equal alleles, and a lookup result would have fewer alleles.
    /// </summary>
    [Test]
    public void SingleAlleleScoringInfo_WithoutSerologies_DoesNotShareItsEmptyCollection()
    {
        var first = SingleAllele(null);
        var second = SingleAllele(null);

        first.MatchingSerologies.Should().BeEmpty();
        second.MatchingSerologies.Should().NotBeSameAs(first.MatchingSerologies);
    }

    #endregion

    #region MultipleAlleleScoringInfo

    [Test]
    public void MultipleAlleleScoringInfo_WhenInputListsChange_KeepsItsCollections()
    {
        var alleles = SingleAlleles();
        var serologies = Serologies();
        var expectedAlleles = alleles.ToList();
        var expectedSerologies = serologies.ToList();
        var info = new MultipleAlleleScoringInfo(alleles, serologies);

        alleles.Clear();
        serologies.Clear();

        info.AlleleScoringInfos.Should().Equal(expectedAlleles);
        info.MatchingSerologies.Should().Equal(expectedSerologies);
    }

    [Test]
    public void MultipleAlleleScoringInfo_CollectionsAreReadOnly()
    {
        var info = new MultipleAlleleScoringInfo(SingleAlleles(), Serologies());

        ShouldBeReadOnly(info.AlleleScoringInfos, SingleAllele(Serologies()));
        ShouldBeReadOnly(info.MatchingSerologies, Serology());
    }

    [Test]
    public void MultipleAlleleScoringInfo_WhenMadeByJsonDeserialisation_CollectionsAreReadOnly()
    {
        var info = RoundTrip(new MultipleAlleleScoringInfo(SingleAlleles(), Serologies()));

        ShouldBeReadOnly(info.AlleleScoringInfos, SingleAllele(Serologies()));
        ShouldBeReadOnly(info.MatchingSerologies, Serology());
        info.AlleleScoringInfos.Should().AllSatisfy(allele => ShouldBeReadOnly(allele.MatchingSerologies, Serology()));
    }

    #endregion

    #region ConsolidatedMolecularScoringInfo

    [Test]
    public void ConsolidatedMolecularScoringInfo_WhenInputListsChange_KeepsItsCollections()
    {
        var pGroups = fixture.CreateMany<string>().ToList();
        var gGroups = fixture.CreateMany<string>().ToList();
        var serologies = Serologies();
        var expectedPGroups = pGroups.ToList();
        var expectedGGroups = gGroups.ToList();
        var expectedSerologies = serologies.ToList();
        var info = new ConsolidatedMolecularScoringInfo(pGroups, gGroups, serologies);

        pGroups.Clear();
        gGroups.Clear();
        serologies.Clear();

        info.MatchingPGroups.Should().Equal(expectedPGroups);
        info.MatchingGGroups.Should().Equal(expectedGGroups);
        info.MatchingSerologies.Should().Equal(expectedSerologies);
    }

    [Test]
    public void ConsolidatedMolecularScoringInfo_CollectionsAreReadOnly()
    {
        var info = new ConsolidatedMolecularScoringInfo(fixture.CreateMany<string>(), fixture.CreateMany<string>(), Serologies());

        ShouldBeReadOnly(info.MatchingPGroups, fixture.Create<string>());
        ShouldBeReadOnly(info.MatchingGGroups, fixture.Create<string>());
        ShouldBeReadOnly(info.MatchingSerologies, Serology());
    }

    [Test]
    public void ConsolidatedMolecularScoringInfo_WhenMadeByJsonDeserialisation_CollectionsAreReadOnly()
    {
        var info = RoundTrip(new ConsolidatedMolecularScoringInfo(fixture.CreateMany<string>(), fixture.CreateMany<string>(), Serologies()));

        ShouldBeReadOnly(info.MatchingPGroups, fixture.Create<string>());
        ShouldBeReadOnly(info.MatchingGGroups, fixture.Create<string>());
        ShouldBeReadOnly(info.MatchingSerologies, Serology());
    }

    #endregion

    #region SerologyScoringInfo

    [Test]
    public void SerologyScoringInfo_WhenInputListsChange_KeepsItsCollections()
    {
        var serologies = Serologies();
        var gGroups = fixture.CreateMany<string>().ToList();
        var pGroups = fixture.CreateMany<string>().ToList();
        var expectedSerologies = serologies.ToList();
        var expectedGGroups = gGroups.ToList();
        var expectedPGroups = pGroups.ToList();
        var info = new SerologyScoringInfo(serologies, gGroups, pGroups);

        serologies.Clear();
        gGroups.Clear();
        pGroups.Clear();

        info.MatchingSerologies.Should().Equal(expectedSerologies);
        info.MatchingGGroups.Should().Equal(expectedGGroups);
        info.MatchingPGroups.Should().Equal(expectedPGroups);
    }

    [Test]
    public void SerologyScoringInfo_CollectionsAreReadOnly()
    {
        var info = new SerologyScoringInfo(Serologies(), fixture.CreateMany<string>(), fixture.CreateMany<string>());

        ShouldBeReadOnly(info.MatchingSerologies, Serology());
        ShouldBeReadOnly(info.MatchingGGroups, fixture.Create<string>());
        ShouldBeReadOnly(info.MatchingPGroups, fixture.Create<string>());
    }

    [Test]
    public void SerologyScoringInfo_WhenMadeByJsonDeserialisation_CollectionsAreReadOnly()
    {
        var info = RoundTrip(new SerologyScoringInfo(Serologies(), fixture.CreateMany<string>(), fixture.CreateMany<string>()));

        ShouldBeReadOnly(info.MatchingSerologies, Serology());
        ShouldBeReadOnly(info.MatchingGGroups, fixture.Create<string>());
        ShouldBeReadOnly(info.MatchingPGroups, fixture.Create<string>());
    }

    #endregion

    private static void ShouldBeReadOnly<T>(IEnumerable<T> collection, T item)
    {
        var add = () => ((ICollection<T>)collection).Add(item);

        add.Should().Throw<NotSupportedException>();
    }

    private static T RoundTrip<T>(T info) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(info));

    private SerologyEntry Serology() =>
        new(fixture.Create<string>(), fixture.Create<SerologySubtype>(), fixture.Create<bool>());

    private List<SerologyEntry> Serologies() => Enumerable.Range(0, 3).Select(_ => Serology()).ToList();

    private SingleAlleleScoringInfo SingleAllele(IEnumerable<SerologyEntry> serologies) =>
        new(fixture.Create<string>(), AlleleTypingStatus.GetDefaultStatus(), fixture.Create<string>(), fixture.Create<string>(), serologies);

    private List<SingleAlleleScoringInfo> SingleAlleles() => Enumerable.Range(0, 3).Select(_ => SingleAllele(Serologies())).ToList();
}
