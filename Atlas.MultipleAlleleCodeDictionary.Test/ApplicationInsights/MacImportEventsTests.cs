using System;
using System.Collections.Generic;
using System.IO;
using Atlas.Common.ApplicationInsights;
using Atlas.MultipleAlleleCodeDictionary.ApplicationInsights;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MultipleAlleleCodeDictionary.Test.ApplicationInsights;

[TestFixture]
internal class MacImportEventsTests
{
    private Fixture fixture;
    private IAtlasLogger logger;
    private MacImportEvents macImportEvents;

    private Dictionary<string, string> sentProperties;
    private Dictionary<string, double> sentMetrics;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        logger = Substitute.For<IAtlasLogger>();
        macImportEvents = new MacImportEvents(logger);

        sentProperties = null;
        sentMetrics = null;
        logger.SendEvent(
            Arg.Any<string>(),
            Arg.Any<LogLevel>(),
            Arg.Do<Dictionary<string, string>>(properties => sentProperties = properties),
            Arg.Do<Dictionary<string, double>>(metrics => sentMetrics = metrics));
    }

    [Test]
    public void ImportSucceeded_SendsTheCompletedEventAtInfo()
    {
        macImportEvents.ImportSucceeded(fixture.Create<int>(), fixture.Create<TimeSpan>());

        logger.Received(1).SendEvent(
            MacImportEvents.CompletedEventName,
            LogLevel.Info,
            Arg.Any<Dictionary<string, string>>(),
            Arg.Any<Dictionary<string, double>>());
    }

    [Test]
    public void ImportSucceeded_SendsOnlyTheSuccessProperty()
    {
        macImportEvents.ImportSucceeded(fixture.Create<int>(), fixture.Create<TimeSpan>());

        sentProperties.Should().BeEquivalentTo(new Dictionary<string, string> { { "Success", "true" } });
    }

    [Test]
    public void ImportSucceeded_SendsTheAddedMacCountAndTheDurationAsMetrics()
    {
        var addedMacCount = fixture.Create<int>();
        var duration = fixture.Create<TimeSpan>();

        macImportEvents.ImportSucceeded(addedMacCount, duration);

        sentMetrics.Should().BeEquivalentTo(new Dictionary<string, double>
        {
            { "AddedMacCount", addedMacCount },
            { "DurationMs", duration.TotalMilliseconds }
        });
    }

    [Test]
    public void ImportFailed_SendsTheCompletedEventAtWarn()
    {
        macImportEvents.ImportFailed(fixture.Create<MacImportFailureType>(), new InvalidOperationException(), fixture.Create<TimeSpan>());

        logger.Received(1).SendEvent(
            MacImportEvents.CompletedEventName,
            LogLevel.Warn,
            Arg.Any<Dictionary<string, string>>(),
            Arg.Any<Dictionary<string, double>>());
    }

    [TestCase(MacImportFailureType.MacFile)]
    [TestCase(MacImportFailureType.Storage)]
    public void ImportFailed_WithAnExceptionThatWrapsNoOther_SendsTheSuccessFailureTypeAndExceptionTypeProperties(MacImportFailureType failureType)
    {
        macImportEvents.ImportFailed(failureType, new InvalidOperationException(fixture.Create<string>()), fixture.Create<TimeSpan>());

        sentProperties.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "Success", "false" },
            { "FailureType", failureType.ToString() },
            { "ExceptionType", nameof(InvalidOperationException) }
        });
    }

    [Test]
    public void ImportFailed_WithAWrappingException_AlsoSendsTheTypeOfTheInnermostException()
    {
        var failureType = fixture.Create<MacImportFailureType>();
        var innermostException = new TimeoutException(fixture.Create<string>());
        var exception = new InvalidOperationException(fixture.Create<string>(), new IOException(fixture.Create<string>(), innermostException));

        macImportEvents.ImportFailed(failureType, exception, fixture.Create<TimeSpan>());

        sentProperties.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "Success", "false" },
            { "FailureType", failureType.ToString() },
            { "ExceptionType", nameof(InvalidOperationException) },
            { "InnerExceptionType", nameof(TimeoutException) }
        });
    }

    [Test]
    public void ImportFailed_SendsOnlyTheDurationAsAMetric()
    {
        var duration = fixture.Create<TimeSpan>();

        macImportEvents.ImportFailed(fixture.Create<MacImportFailureType>(), new InvalidOperationException(), duration);

        sentMetrics.Should().BeEquivalentTo(new Dictionary<string, double> { { "DurationMs", duration.TotalMilliseconds } });
    }

    [Test]
    public void ImportFailed_SendsNoExceptionMessage()
    {
        var outerMessage = fixture.Create<string>();
        var innerMessage = fixture.Create<string>();
        var exception = new InvalidOperationException(outerMessage, new TimeoutException(innerMessage));

        macImportEvents.ImportFailed(fixture.Create<MacImportFailureType>(), exception, fixture.Create<TimeSpan>());

        sentProperties.Values.Should().NotContain(value => value.Contains(outerMessage) || value.Contains(innerMessage));
    }
}
