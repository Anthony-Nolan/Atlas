using Atlas.SearchTracking.Common.Enums;
using AwesomeAssertions;
using NUnit.Framework;

namespace Atlas.SearchTracking.Test.Enums;

[TestFixture]
public class FailureStageTests
{
    // Search Tracking stores the stage name in nvarchar(50) columns.
    private const int StageColumnLength = 50;

    [Test]
    public void MatchPredictionFailureStage_EveryNameFitsInTheStageColumn()
    {
        Enum.GetNames<MatchPredictionFailureStage>().Should().OnlyContain(name => name.Length <= StageColumnLength);
    }

    [Test]
    public void MatchingAlgorithmFailureStage_EveryNameFitsInTheStageColumn()
    {
        Enum.GetNames<MatchingAlgorithmFailureStage>().Should().OnlyContain(name => name.Length <= StageColumnLength);
    }
}
