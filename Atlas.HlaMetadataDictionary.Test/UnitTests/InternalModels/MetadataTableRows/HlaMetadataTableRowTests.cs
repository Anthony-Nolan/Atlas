using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata.ScoringMetadata;
using Atlas.HlaMetadataDictionary.InternalModels.MetadataTableRows;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.HlaMetadataDictionary.Test.UnitTests.InternalModels.MetadataTableRows;

[TestFixture]
internal class HlaMetadataTableRowTests
{
    private HlaMetadataTableRow row;

    [SetUp]
    public void SetUp()
    {
        row = new HlaMetadataTableRow();
    }

    [Test]
    public void GetOrCreateSharedScoringMetadata_WhenCalledAgain_ReturnsTheSameObjectWithoutConvertingAgain()
    {
        var conversions = 0;
        IHlaScoringMetadata Create(HlaMetadataTableRow _)
        {
            conversions++;
            return Substitute.For<IHlaScoringMetadata>();
        }

        var first = row.GetOrCreateSharedScoringMetadata(Create);
        var second = row.GetOrCreateSharedScoringMetadata(Create);

        second.Should().BeSameAs(first);
        conversions.Should().Be(1);
    }

    [Test]
    public async Task GetOrCreateSharedScoringMetadata_WhenCalledInParallel_ConvertsOnceAndReturnsTheSameObjectToEachCaller()
    {
        const int callerCount = 16;
        var conversions = 0;
        using var start = new ManualResetEventSlim();
        IHlaScoringMetadata Create(HlaMetadataTableRow _)
        {
            Interlocked.Increment(ref conversions);
            Thread.Sleep(TimeSpan.FromMilliseconds(50));
            return Substitute.For<IHlaScoringMetadata>();
        }

        var callers = Enumerable.Range(0, callerCount)
            .Select(_ => Task.Run(() =>
            {
                start.Wait();
                return row.GetOrCreateSharedScoringMetadata(Create);
            }))
            .ToList();
        start.Set();
        var results = await Task.WhenAll(callers);

        results.Should().AllSatisfy(result => result.Should().BeSameAs(results[0]));
        conversions.Should().Be(1);
    }

    [Test]
    public void GetOrCreateSharedScoringMetadata_WhenConversionThrows_KeepsNothingAndConvertsAgainOnTheNextCall()
    {
        var expected = Substitute.For<IHlaScoringMetadata>();

        var failedCall = () => row.GetOrCreateSharedScoringMetadata(_ => throw new InvalidOperationException());
        failedCall.Should().Throw<InvalidOperationException>();

        var result = row.GetOrCreateSharedScoringMetadata(_ => expected);

        result.Should().BeSameAs(expected);
    }
}
