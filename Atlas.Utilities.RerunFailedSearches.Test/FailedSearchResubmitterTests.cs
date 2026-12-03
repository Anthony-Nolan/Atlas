using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace Atlas.Utilities.RerunFailedSearches.Test;

[TestFixture]
public class FailedSearchResubmitterTests
{
    private const string NotificationJson =
        "{\"SearchRequestId\":\"original\",\"RepeatSearchRequestId\":\"repeat\",\"WasSuccessful\":true," +
        "\"SearchRequest\":{\"ParallelMatchPrediction\":true,\"UsePrecomputedGenotypeSets\":true,\"DonorType\":\"Adult\"}}";

    [TestCase(true)]
    [TestCase(false)]
    public void WithParallelMatchPrediction_SetsForcedValue(bool forced)
    {
        var result = JObject.Parse(FailedSearchResubmitter.WithParallelMatchPrediction(NotificationJson, forced));

        result["SearchRequest"]!["ParallelMatchPrediction"]!.Value<bool>().Should().Be(forced);
    }

    [Test]
    public void WithParallelMatchPrediction_KeepsRestOfBody()
    {
        var result = JObject.Parse(FailedSearchResubmitter.WithParallelMatchPrediction(NotificationJson, false));

        result["SearchRequestId"]!.Value<string>().Should().Be("original");
        result["RepeatSearchRequestId"]!.Value<string>().Should().Be("repeat");
        result["WasSuccessful"]!.Value<bool>().Should().BeTrue();
        result["SearchRequest"]!["UsePrecomputedGenotypeSets"]!.Value<bool>().Should().BeTrue();
        result["SearchRequest"]!["DonorType"]!.Value<string>().Should().Be("Adult");
    }

    [Test]
    public void WithParallelMatchPrediction_WhenNoSearchRequest_Throws()
    {
        var act = () => FailedSearchResubmitter.WithParallelMatchPrediction("{\"SearchRequestId\":\"original\"}", false);

        act.Should().Throw<InvalidOperationException>();
    }
}
