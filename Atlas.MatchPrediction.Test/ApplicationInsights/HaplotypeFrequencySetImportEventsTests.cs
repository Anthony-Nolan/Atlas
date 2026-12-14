using System;
using System.Collections.Generic;
using Atlas.Common.ApplicationInsights;
using Atlas.MatchPrediction.ApplicationInsights;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchPrediction.Test.ApplicationInsights;

[TestFixture]
internal class HaplotypeFrequencySetImportEventsTests
{
    private Fixture fixture;
    private IAtlasLogger logger;
    private HaplotypeFrequencySetImportEvents importEvents;

    private Dictionary<string, string> sentProperties;
    private Dictionary<string, double> sentMetrics;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        logger = Substitute.For<IAtlasLogger>();
        importEvents = new HaplotypeFrequencySetImportEvents(logger);

        sentProperties = null;
        sentMetrics = null;
        logger.SendEvent(
            Arg.Any<string>(),
            Arg.Any<LogLevel>(),
            Arg.Do<Dictionary<string, string>>(properties => sentProperties = properties),
            Arg.Do<Dictionary<string, double>>(metrics => sentMetrics = metrics));
    }

    [Test]
    public void ImportFailed_SendsTheFailedEventAtWarn()
    {
        importEvents.ImportFailed(
            fixture.Create<string>(),
            fixture.Create<DateTimeOffset>(),
            fixture.Create<HaplotypeFrequencySetImportFailureType>());

        logger.Received(1).SendEvent(
            HaplotypeFrequencySetImportEvents.FailedEventName,
            LogLevel.Warn,
            Arg.Any<Dictionary<string, string>>(),
            Arg.Any<Dictionary<string, double>>());
    }

    [Test]
    public void ImportFailed_WithAnUploadTime_SendsOnlyTheFileNameTheUploadTimeAndTheFailureType()
    {
        var fileName = fixture.Create<string>();
        var uploadedDateTime = fixture.Create<DateTimeOffset>();
        var failureType = fixture.Create<HaplotypeFrequencySetImportFailureType>();

        importEvents.ImportFailed(fileName, uploadedDateTime, failureType);

        sentProperties.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "FileName", fileName },
            { "UploadedDateTime", HaplotypeFrequencySetImportEvents.FormatEventTime(uploadedDateTime) },
            { "FailureType", failureType.ToString() }
        });
    }

    [Test]
    public void ImportFailed_WithNoUploadTime_SendsNoUploadTime()
    {
        var fileName = fixture.Create<string>();
        var failureType = fixture.Create<HaplotypeFrequencySetImportFailureType>();

        importEvents.ImportFailed(fileName, null, failureType);

        sentProperties.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "FileName", fileName },
            { "FailureType", failureType.ToString() }
        });
    }

    [Test]
    public void ImportFailed_SendsNoMetrics()
    {
        importEvents.ImportFailed(
            fixture.Create<string>(),
            fixture.Create<DateTimeOffset>(),
            fixture.Create<HaplotypeFrequencySetImportFailureType>());

        sentMetrics.Should().BeNull();
    }

    [Test]
    public void FormatEventTime_GivesTheUtcTimeInTheInvariantCultureWithAUtcSuffix()
    {
        var time = new DateTimeOffset(2026, 12, 11, 15, 30, 45, TimeSpan.FromHours(1));

        var formatted = HaplotypeFrequencySetImportEvents.FormatEventTime(time);

        formatted.Should().Be("12/11/2026 14:30:45 UTC");
    }
}
