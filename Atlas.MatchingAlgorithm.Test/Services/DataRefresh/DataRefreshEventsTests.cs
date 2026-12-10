using System;
using System.Collections.Generic;
using System.Globalization;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Services.DataRefresh;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.DataRefresh;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.DataRefresh;

[TestFixture]
internal class DataRefreshEventsTests
{
    private Fixture fixture;
    private IAtlasLogger logger;
    private DataRefreshEvents dataRefreshEvents;

    private string sentName;
    private LogLevel? sentLevel;
    private Dictionary<string, string> sentProps;
    private Dictionary<string, double> sentMetrics;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        logger = Substitute.For<IAtlasLogger>();

        sentName = null;
        sentLevel = null;
        sentProps = null;
        sentMetrics = null;
        logger.SendEvent(
            Arg.Do<string>(name => sentName = name),
            Arg.Do<LogLevel>(level => sentLevel = level),
            Arg.Do<Dictionary<string, string>>(props => sentProps = props),
            Arg.Do<Dictionary<string, double>>(metrics => sentMetrics = metrics));

        dataRefreshEvents = new DataRefreshEvents(logger);
    }

    [Test]
    public void StageStarted_SendsStageStartedEvent_WithRecordIdStageAndExecutionMode()
    {
        var recordId = fixture.Create<int>();
        var stage = fixture.Create<DataRefreshStage>();
        var executionMode = fixture.Create<DataRefreshStageExecutionMode>();

        dataRefreshEvents.StageStarted(recordId, stage, executionMode);

        sentName.Should().Be(DataRefreshEvents.StageStartedEventName);
        sentLevel.Should().Be(LogLevel.Info);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "DataRefreshRecordId", recordId.ToString(CultureInfo.InvariantCulture) },
            { "Stage", stage.ToString() },
            { "ExecutionMode", executionMode.ToString() }
        });
        sentMetrics.Should().BeNullOrEmpty();
    }

    [Test]
    public void StageCompleted_SendsStageCompletedEvent_WithDurationMetric()
    {
        var recordId = fixture.Create<int>();
        var stage = fixture.Create<DataRefreshStage>();
        var executionMode = fixture.Create<DataRefreshStageExecutionMode>();
        var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());

        dataRefreshEvents.StageCompleted(recordId, stage, executionMode, duration);

        sentName.Should().Be(DataRefreshEvents.StageCompletedEventName);
        sentLevel.Should().Be(LogLevel.Info);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "DataRefreshRecordId", recordId.ToString(CultureInfo.InvariantCulture) },
            { "Stage", stage.ToString() },
            { "ExecutionMode", executionMode.ToString() }
        });
        sentMetrics.Should().BeEquivalentTo(new Dictionary<string, double>
        {
            { "DurationMs", duration.TotalMilliseconds }
        });
    }

    [Test]
    public void StageCompletedByManualDecision_SendsStageCompletedEvent_WithTheDecisionAndNoMetrics()
    {
        var recordId = fixture.Create<int>();
        var stage = fixture.Create<DataRefreshStage>();
        var decision = fixture.Create<DataRefreshManualDecision>();

        dataRefreshEvents.StageCompletedByManualDecision(recordId, stage, decision);

        sentName.Should().Be(DataRefreshEvents.StageCompletedEventName);
        sentLevel.Should().Be(LogLevel.Info);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "DataRefreshRecordId", recordId.ToString(CultureInfo.InvariantCulture) },
            { "Stage", stage.ToString() },
            { "ManualDecision", decision.ToString() }
        });
        sentMetrics.Should().BeNullOrEmpty();
    }

    [Test]
    public void RefreshSucceeded_SendsCompletedEvent_WithSuccessTrue()
    {
        var record = ARecord(TransientDatabase.DatabaseA);
        var hlaNomenclatureVersion = fixture.Create<string>();
        var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());

        dataRefreshEvents.RefreshSucceeded(record, hlaNomenclatureVersion, record.RefreshRequestedUtc + duration);

        sentName.Should().Be(DataRefreshEvents.CompletedEventName);
        sentLevel.Should().Be(LogLevel.Info);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "DataRefreshRecordId", record.Id.ToString(CultureInfo.InvariantCulture) },
            { "Success", "true" },
            { "TargetDatabase", "A" },
            { "HlaNomenclatureVersion", hlaNomenclatureVersion }
        });
        sentMetrics.Should().BeEquivalentTo(new Dictionary<string, double>
        {
            { "DurationMs", duration.TotalMilliseconds }
        });
    }

    [TestCase(TransientDatabase.DatabaseA, "A")]
    [TestCase(TransientDatabase.DatabaseB, "B")]
    public void RefreshSucceeded_SendsTargetDatabaseAsLetter(TransientDatabase database, string expectedTargetDatabase)
    {
        var record = ARecord(database);

        dataRefreshEvents.RefreshSucceeded(record, fixture.Create<string>(), fixture.Create<DateTime>());

        sentProps["TargetDatabase"].Should().Be(expectedTargetDatabase);
    }

    [Test]
    public void RefreshFailed_WithError_SendsSuccessFalseFailureTypeAndExceptionTypeName()
    {
        var record = ARecord(TransientDatabase.DatabaseB);
        record.HlaNomenclatureVersion = fixture.Create<string>();
        var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());

        dataRefreshEvents.RefreshFailed(
            record,
            record.RefreshRequestedUtc + duration,
            DataRefreshFailureType.Error,
            new InvalidOperationException(fixture.Create<string>()));

        sentName.Should().Be(DataRefreshEvents.CompletedEventName);
        sentLevel.Should().Be(LogLevel.Warn);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "DataRefreshRecordId", record.Id.ToString(CultureInfo.InvariantCulture) },
            { "Success", "false" },
            { "TargetDatabase", "B" },
            { "HlaNomenclatureVersion", record.HlaNomenclatureVersion },
            { "FailureType", nameof(DataRefreshFailureType.Error) },
            { "ExceptionType", nameof(InvalidOperationException) }
        });
        sentMetrics.Should().BeEquivalentTo(new Dictionary<string, double>
        {
            { "DurationMs", duration.TotalMilliseconds }
        });
    }

    [Test]
    public void RefreshFailed_WithWrappedError_SendsInnerExceptionTypeName_OfTheInnermostException()
    {
        var innermostException = new TimeoutException(fixture.Create<string>());
        var exception = new InvalidOperationException(
            fixture.Create<string>(),
            new ArgumentException(fixture.Create<string>(), innermostException));

        dataRefreshEvents.RefreshFailed(ARecord(TransientDatabase.DatabaseA), fixture.Create<DateTime>(), DataRefreshFailureType.Error, exception);

        sentProps["ExceptionType"].Should().Be(nameof(InvalidOperationException));
        sentProps["InnerExceptionType"].Should().Be(nameof(TimeoutException));
    }

    [TestCase(DataRefreshFailureType.ManualDecision)]
    [TestCase(DataRefreshFailureType.Cleanup)]
    public void RefreshFailed_WithManualDecisionOrCleanup_HasNoExceptionType(DataRefreshFailureType failureType)
    {
        var record = ARecord(TransientDatabase.DatabaseA);
        record.HlaNomenclatureVersion = fixture.Create<string>();

        dataRefreshEvents.RefreshFailed(record, fixture.Create<DateTime>(), failureType);

        sentLevel.Should().Be(LogLevel.Warn);
        sentProps.Should().NotContainKey("ExceptionType");
        sentProps.Should().NotContainKey("InnerExceptionType");
        sentProps["FailureType"].Should().Be(failureType.ToString());
        sentProps["Success"].Should().Be("false");
    }

    [Test]
    public void RefreshFailed_WhenRecordHasNoHlaVersion_HasNoHlaNomenclatureVersionProperty()
    {
        var record = ARecord(TransientDatabase.DatabaseA);
        record.HlaNomenclatureVersion = null;

        dataRefreshEvents.RefreshFailed(
            record, fixture.Create<DateTime>(), DataRefreshFailureType.Error, new InvalidOperationException(fixture.Create<string>()));

        sentProps.Should().NotContainKey("HlaNomenclatureVersion");
    }

    private DataRefreshRecord ARecord(TransientDatabase database) => DataRefreshRecordBuilder.New
        .With(r => r.Id, fixture.Create<int>())
        .With(r => r.RefreshRequestedUtc, fixture.Create<DateTime>())
        .WithDatabase(database)
        .Build();
}
