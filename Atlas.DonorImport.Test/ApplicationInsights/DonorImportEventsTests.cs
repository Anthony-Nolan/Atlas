using System;
using System.Collections.Generic;
using System.Globalization;
using Atlas.Common.ApplicationInsights;
using Atlas.DonorImport.ApplicationInsights;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.DonorImport.Test.ApplicationInsights;

[TestFixture]
internal class DonorImportEventsTests
{
    private const string BlobFolder = "/blobServices/default/containers/donors/blobs/differential/";

    private Fixture fixture;
    private IAtlasLogger logger;
    private DonorImportEvents donorImportEvents;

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

        donorImportEvents = new DonorImportEvents(logger);
    }

    private static IEnumerable<DonorImportBadFileType> BadFileTypes() => Enum.GetValues<DonorImportBadFileType>();

    [Test]
    public void SendFileCompleted_SendsCompletedEventWithFileLevelPropertiesAndCounts()
    {
        var fileName = $"{fixture.Create<string>()}.json";
        var uploadTime = DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Utc);
        var importedDonorCount = fixture.Create<int>();
        var failedDonorCount = fixture.Create<int>();
        var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());

        donorImportEvents.SendFileCompleted(
            BlobFolder + fileName,
            uploadTime,
            ["AN", "DKMS"],
            importedDonorCount: importedDonorCount,
            failedDonorCount: failedDonorCount,
            duration: duration);

        sentName.Should().Be(DonorImportEvents.CompletedEventName);
        sentLevel.Should().Be(LogLevel.Info);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "Filename", fileName },
            { "UploadTime", uploadTime.ToString("O", CultureInfo.InvariantCulture) },
            { "RegistryCodes", "AN,DKMS" }
        });
        sentMetrics.Should().BeEquivalentTo(new Dictionary<string, double>
        {
            { "ImportedDonorCount", importedDonorCount },
            { "FailedDonorCount", failedDonorCount },
            { "DurationMs", duration.TotalMilliseconds }
        });
    }

    [Test]
    public void SendFileCompleted_WithNoRegistryCodes_LeavesRegistryCodesOut()
    {
        donorImportEvents.SendFileCompleted(
            BlobFolder + fixture.Create<string>(),
            fixture.Create<DateTime>(),
            [],
            importedDonorCount: fixture.Create<int>(),
            failedDonorCount: fixture.Create<int>(),
            duration: TimeSpan.FromMilliseconds(fixture.Create<int>()));

        sentProps.Should().NotContainKey("RegistryCodes");
    }

    [Test]
    public void SendFileCompleted_WithUploadTimeOfUnspecifiedKind_SendsItAsUtc()
    {
        var uploadTime = DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Unspecified);

        donorImportEvents.SendFileCompleted(
            BlobFolder + fixture.Create<string>(),
            uploadTime,
            [],
            importedDonorCount: fixture.Create<int>(),
            failedDonorCount: fixture.Create<int>(),
            duration: TimeSpan.FromMilliseconds(fixture.Create<int>()));

        var expected = new DateTime(uploadTime.Ticks, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);
        sentProps["UploadTime"].Should().EndWith("Z").And.Be(expected);
    }

    [TestCaseSource(nameof(BadFileTypes))]
    public void SendBadFileFailed_SendsFailedEventWithBadFileCategoryAndSubType(DonorImportBadFileType badFileType)
    {
        var fileName = fixture.Create<string>();
        var uploadTime = DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Utc);

        donorImportEvents.SendBadFileFailed(BlobFolder + fileName, uploadTime, badFileType);

        sentName.Should().Be(DonorImportEvents.FailedEventName);
        sentLevel.Should().Be(LogLevel.Warn);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "Filename", fileName },
            { "UploadTime", uploadTime.ToString("O", CultureInfo.InvariantCulture) },
            { "ReasonCategory", "BadFile" },
            { "SubType", badFileType.ToString() }
        });
        sentMetrics.Should().BeNullOrEmpty();
    }

    [Test]
    public void SendFileDeadLettered_SendsFailedEventWithInternalErrorCategoryAndNoSubType()
    {
        var fileName = fixture.Create<string>();
        var uploadTime = DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Utc);

        donorImportEvents.SendFileDeadLettered(BlobFolder + fileName, uploadTime);

        sentName.Should().Be(DonorImportEvents.FailedEventName);
        sentLevel.Should().Be(LogLevel.Warn);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "Filename", fileName },
            { "UploadTime", uploadTime.ToString("O", CultureInfo.InvariantCulture) },
            { "ReasonCategory", "InternalError" }
        });
        sentMetrics.Should().BeNullOrEmpty();
    }

    [Test]
    public void SendFileStalled_SendsStalledEventWithTimeInProgress()
    {
        var fileName = fixture.Create<string>();
        var uploadTime = DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Utc);
        var timeInProgress = TimeSpan.FromMilliseconds(fixture.Create<int>());

        donorImportEvents.SendFileStalled(fileName, uploadTime, timeInProgress);

        sentName.Should().Be(DonorImportEvents.StalledEventName);
        sentLevel.Should().Be(LogLevel.Warn);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "Filename", fileName },
            { "UploadTime", uploadTime.ToString("O", CultureInfo.InvariantCulture) }
        });
        sentMetrics.Should().BeEquivalentTo(new Dictionary<string, double>
        {
            { "TimeInProgressMs", timeInProgress.TotalMilliseconds }
        });
    }
}
