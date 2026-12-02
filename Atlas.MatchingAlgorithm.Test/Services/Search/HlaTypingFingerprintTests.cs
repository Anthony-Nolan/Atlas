using System;
using System.Collections.Generic;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo;
using Atlas.MatchingAlgorithm.Services.Search;
using AutoFixture;
using AwesomeAssertions;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.Search;

[TestFixture]
public class HlaTypingFingerprintTests
{
    private static readonly Locus[] AllLoci = [Locus.A, Locus.B, Locus.C, Locus.Dpb1, Locus.Dqb1, Locus.Drb1];

    private Fixture fixture;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
    }

    [Test]
    public void Compute_EqualTypingsInDifferentObjects_ReturnsSameFingerprint()
    {
        var typing = BuildTyping();
        var copy = new PhenotypeInfo<string>((locus, position) => new string(typing.GetPosition(locus, position).AsSpan()));

        copy.GetPosition(Locus.A, LocusPosition.One).Should().NotBeSameAs(typing.GetPosition(Locus.A, LocusPosition.One));
        HlaTypingFingerprint.Compute(copy).Should().Be(HlaTypingFingerprint.Compute(typing));
    }

    [TestCaseSource(nameof(AllPositions))]
    public void Compute_TypingsDifferAtOnePosition_ReturnsDifferentFingerprints(Locus locus, LocusPosition position)
    {
        var typing = BuildTyping();
        var changedTyping = typing.SetPosition(locus, position, fixture.Create<string>());

        HlaTypingFingerprint.Compute(changedTyping).Should().NotBe(HlaTypingFingerprint.Compute(typing));
    }

    [Test]
    public void Compute_NullNameAndEmptyName_ReturnDifferentFingerprints()
    {
        var typing = BuildTyping();
        var withNullName = typing.SetPosition(Locus.C, LocusPosition.Two, null);
        var withEmptyName = typing.SetPosition(Locus.C, LocusPosition.Two, string.Empty);

        HlaTypingFingerprint.Compute(withNullName).Should().NotBe(HlaTypingFingerprint.Compute(withEmptyName));
    }

    [Test]
    public void Compute_SameTextSplitAtAnotherPositionBoundary_ReturnsDifferentFingerprints()
    {
        var typing = BuildTyping();
        var (head, middle, tail) = (fixture.Create<string>(), fixture.Create<string>(), fixture.Create<string>());
        var first = typing.SetLocus(Locus.A, head + middle, tail);
        var second = typing.SetLocus(Locus.A, head, middle + tail);

        HlaTypingFingerprint.Compute(second).Should().NotBe(HlaTypingFingerprint.Compute(first));
    }

    [Test]
    public void Compute_PositionsSwapped_ReturnsDifferentFingerprint()
    {
        var typing = BuildTyping();
        var position1 = typing.GetPosition(Locus.B, LocusPosition.One);
        var position2 = typing.GetPosition(Locus.B, LocusPosition.Two);
        var swapped = typing.SetLocus(Locus.B, position2, position1);

        HlaTypingFingerprint.Compute(swapped).Should().NotBe(HlaTypingFingerprint.Compute(typing));
    }

    private static IEnumerable<TestCaseData> AllPositions()
    {
        foreach (var locus in AllLoci)
        {
            yield return new TestCaseData(locus, LocusPosition.One);
            yield return new TestCaseData(locus, LocusPosition.Two);
        }
    }

    private PhenotypeInfo<string> BuildTyping()
    {
        var typing = new PhenotypeInfo<string>();
        foreach (var locus in AllLoci)
        {
            typing = typing.SetLocus(locus, fixture.Create<string>(), fixture.Create<string>());
        }

        return typing;
    }
}
