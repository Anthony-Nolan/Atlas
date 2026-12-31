using System.Linq;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.HLATypings;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata.ScoringMetadata;
using AutoFixture;
using AwesomeAssertions;
using NUnit.Framework;

namespace Atlas.HlaMetadataDictionary.Test.UnitTests.Models.ScoringMetadata;

/// <summary>
/// Some alleles have no G group: for example, a reserved name that was never given a sequence, or some null alleles.
/// </summary>
[TestFixture]
internal class SingleAlleleScoringInfoTests
{
    private Fixture fixture;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
    }

    [Test]
    public void GetHashCode_WhenNoGGroup_DoesNotThrow()
    {
        var info = SingleAllele(gGroup: null);

        var act = () => info.GetHashCode();

        act.Should().NotThrow();
    }

    [Test]
    public void MatchingGGroups_WhenNoGGroup_IsEmpty()
    {
        var info = SingleAllele(gGroup: null);

        info.MatchingGGroups.Should().BeEmpty();
    }

    [Test]
    public void MatchingGGroups_WhenGGroup_HasThatGGroup()
    {
        var gGroup = fixture.Create<string>();
        var info = SingleAllele(gGroup);

        info.MatchingGGroups.Should().Equal(gGroup);
    }

    [Test]
    public void MultipleAlleleScoringInfo_MatchingGGroups_LeavesOutAlleleWithNoGGroup()
    {
        var gGroups = fixture.CreateMany<string>().ToList();
        var alleles = gGroups.Select(SingleAllele).Append(SingleAllele(gGroup: null));
        var info = new MultipleAlleleScoringInfo(alleles, Enumerable.Empty<SerologyEntry>());

        info.MatchingGGroups.Should().Equal(gGroups);
    }

    private SingleAlleleScoringInfo SingleAllele(string gGroup) =>
        new(fixture.Create<string>(), AlleleTypingStatus.GetDefaultStatus(), fixture.Create<string>(), gGroup);
}
