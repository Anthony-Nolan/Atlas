using Atlas.Client.Models.SupportMessages;
using Atlas.Common.Notifications;
using Atlas.DonorImport.ApplicationInsights;
using Atlas.DonorImport.Data.Models;
using Atlas.DonorImport.Exceptions;
using Atlas.DonorImport.ExternalInterface.Models;
using Atlas.DonorImport.ExternalInterface.Settings;
using Atlas.DonorImport.FileSchema.Models;
using Atlas.DonorImport.Logger;
using Atlas.DonorImport.Services;
using Atlas.DonorImport.Test.TestHelpers.Builders;
using Atlas.DonorImport.Test.TestHelpers.Builders.ExternalModels;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Atlas.DonorImport.Test.Services;

[TestFixture]
internal class DonorFileImporterTests
{
    private DonorFileImporter donorFileImporter;

    private DonorImportSettings settings;

    private Fixture fixture;
    private IDonorImportFileParser donorImportFileParser;
    private ILazilyParsingDonorFile lazilyParsingDonorFile;
    private IDonorRecordChangeApplier donorRecordChangeApplier;
    private IDonorImportFileHistoryService donorImportFileHistoryService;
    private IDonorImportMessageSender donorImportMessageSender;
    private IDonorImportLogger<DonorImportLoggingContext> logger;
    private INotificationSender notificationSender;
    private IDonorImportLogService donorLogService;
    private IDonorUpdateCategoriser donorUpdateCategoriser;
    private IDonorImportEvents donorImportEvents;
    private FakeTimeProvider timeProvider;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        settings = new DonorImportSettings();
        donorImportFileParser = Substitute.For<IDonorImportFileParser>();
        lazilyParsingDonorFile = Substitute.For<ILazilyParsingDonorFile>();
        donorRecordChangeApplier = Substitute.For<IDonorRecordChangeApplier>();
        donorImportFileHistoryService = Substitute.For<IDonorImportFileHistoryService>();
        donorImportMessageSender = Substitute.For<IDonorImportMessageSender>();
        notificationSender = Substitute.For<INotificationSender>();
        logger = Substitute.For<IDonorImportLogger<DonorImportLoggingContext>>();
        donorLogService = Substitute.For<IDonorImportLogService>();
        donorUpdateCategoriser = Substitute.For<IDonorUpdateCategoriser>();
        donorImportEvents = Substitute.For<IDonorImportEvents>();
        timeProvider = new FakeTimeProvider(fixture.Create<DateTimeOffset>());

        donorFileImporter = new DonorFileImporter(
            fileParser: donorImportFileParser,
            donorRecordChangeApplier: donorRecordChangeApplier,
            donorImportFileHistoryService: donorImportFileHistoryService,
            notificationSender: notificationSender,
            donorLogService: donorLogService,
            donorUpdateCategoriser: donorUpdateCategoriser,
            loggingContext: new DonorImportLoggingContext(),
            logger: logger,
            donorImportMessageSender: donorImportMessageSender,
            settings: settings,
            donorImportEvents: donorImportEvents,
            timeProvider: timeProvider);

        donorImportFileParser.PrepareToLazilyParseDonorUpdates(default).ReturnsForAnyArgs(lazilyParsingDonorFile);
    }

    private static IEnumerable<TestCaseData> BadFileExceptions()
    {
        yield return new TestCaseData(new EmptyDonorFileException(), DonorImportBadFileType.EmptyFile);
        yield return new TestCaseData(new MalformedDonorFileException("malformed"), DonorImportBadFileType.MalformedFile);
        yield return new TestCaseData(new DonorFormatException(new Exception()), DonorImportBadFileType.DonorFormatError);
        yield return new TestCaseData(new DuplicateDonorException("duplicate"), DonorImportBadFileType.DuplicateDonor);
        yield return new TestCaseData(new DonorNotFoundException("not found"), DonorImportBadFileType.DonorNotFound);
    }

    [Test]
    public async Task ImportDonorFile_WhenUpdateModeIsFull_AndAllowFullModeImportSettingIsFalse_RejectsImportFileAndSendsNotification()
    {
        var file = DonorImportFileBuilder.NewWithoutContents.Build();
        settings.AllowFullModeImport = false;
        lazilyParsingDonorFile.ReadUpdateMode().Returns(UpdateMode.Full);

        await donorFileImporter.ImportDonorFile(file);

        var expectedMessage = "Importing donors with Full mode is not allowed when allowFullModeImport is false.";
        var expectedDescription = $"Donor file: {file.FileLocation}";

        lazilyParsingDonorFile.DidNotReceiveWithAnyArgs().ReadLazyDonorUpdates();

        await donorImportFileHistoryService.Received().RegisterFailedDonorImportWithPermanentError(file);
        await notificationSender.Received().SendAlert(expectedMessage, expectedDescription, Priority.Medium, nameof(DonorFileImporter.ImportDonorFile));
        logger.Received().SendTrace(expectedMessage, Common.ApplicationInsights.LogLevel.Warn);
        donorImportEvents.Received(1).SendBadFileFailed(file.FileLocation, file.UploadTime, DonorImportBadFileType.FullModeNotAllowed);
    }

    [TestCase(UpdateMode.Full, true)]
    [TestCase(UpdateMode.Differential, true)]
    [TestCase(UpdateMode.Differential, false)]
    public async Task ImportDonorFile_AcceptImportFile(UpdateMode updateMode, bool allowFullModelImport)
    {
        var file = DonorImportFileBuilder.NewWithoutContents.Build();
        settings.AllowFullModeImport = allowFullModelImport;
        lazilyParsingDonorFile.ReadUpdateMode().Returns(updateMode);

        await donorFileImporter.ImportDonorFile(file);

        lazilyParsingDonorFile.ReceivedWithAnyArgs().ReadLazyDonorUpdates();
        await donorImportFileHistoryService.ReceivedWithAnyArgs().RegisterSuccessfulDonorImport(default);

        await notificationSender.DidNotReceiveWithAnyArgs().SendAlert(default, default, default, default);
    }

    [Test]
    public async Task ImportDonorFile_DisposeIsCalledOnILazilyParsingDonorFile()
    {
        var file = DonorImportFileBuilder.NewWithDefaultContents.Build();

        await donorFileImporter.ImportDonorFile(file);

        lazilyParsingDonorFile.Received().Dispose();
    }

    [Test]
    public async Task ImportDonorFile_WhenNewFileCompletes_SendsCompletedEventWithCountsOfThisImport()
    {
        var file = DonorImportFileBuilder.NewWithoutContents.Build();
        var validDonorCount = fixture.Create<int>();
        var invalidDonorCount = fixture.Create<int>();
        var registryCodes = fixture.CreateMany<string>().ToList();
        var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());
        SetUpDonorsInFile(file, skippedDonorCount: 0, validDonorCount: validDonorCount, invalidDonorCount: invalidDonorCount);
        lazilyParsingDonorFile.RegistryCodes.Returns(registryCodes);
        donorImportFileHistoryService.RegisterStartOfDonorImport(file).Returns((DonorImportHistoryRecord)null);
        donorImportFileHistoryService.When(x => x.RegisterSuccessfulDonorImport(file)).Do(_ => timeProvider.Advance(duration));

        await donorFileImporter.ImportDonorFile(file);

        donorImportEvents.Received(1).SendFileCompleted(
            file.FileLocation,
            file.UploadTime,
            registryCodes,
            importedDonorCount: validDonorCount,
            failedDonorCount: invalidDonorCount,
            duration: duration);
    }

    [Test]
    public async Task ImportDonorFile_WhenRetriedFileCompletes_SendsCompletedEventWithWholeFileCountsAndTimeFromFirstStart()
    {
        var file = DonorImportFileBuilder.NewWithoutContents.Build();
        var earlierImportedDonorCount = fixture.Create<int>();
        var earlierFailedDonorCount = fixture.Create<int>();
        var validDonorCount = fixture.Create<int>();
        var invalidDonorCount = fixture.Create<int>();
        var timeBeforeThisAttempt = TimeSpan.FromMilliseconds(fixture.Create<int>());
        var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());
        var importBegin = DateTime.SpecifyKind(timeProvider.GetUtcNow().UtcDateTime - timeBeforeThisAttempt, DateTimeKind.Unspecified);
        SetUpDonorsInFile(file, skippedDonorCount: earlierImportedDonorCount, validDonorCount: validDonorCount, invalidDonorCount: invalidDonorCount);
        donorImportFileHistoryService.RegisterStartOfDonorImport(file).Returns(new DonorImportHistoryRecord
        {
            ImportedDonorsCount = earlierImportedDonorCount,
            FailedDonorCount = earlierFailedDonorCount,
            ImportBegin = importBegin
        });
        donorImportFileHistoryService.When(x => x.RegisterSuccessfulDonorImport(file)).Do(_ => timeProvider.Advance(duration));

        await donorFileImporter.ImportDonorFile(file);

        donorImportEvents.Received(1).SendFileCompleted(
            file.FileLocation,
            file.UploadTime,
            Arg.Any<IReadOnlyCollection<string>>(),
            importedDonorCount: earlierImportedDonorCount + validDonorCount,
            failedDonorCount: earlierFailedDonorCount + invalidDonorCount,
            duration: timeBeforeThisAttempt + duration);
    }

    [TestCaseSource(nameof(BadFileExceptions))]
    public async Task ImportDonorFile_WithBadFile_SendsFailedEventWithBadFileType(Exception exception, DonorImportBadFileType expectedBadFileType)
    {
        var file = DonorImportFileBuilder.NewWithoutContents.Build();
        lazilyParsingDonorFile.ReadUpdateMode().Throws(exception);

        await donorFileImporter.ImportDonorFile(file);

        donorImportEvents.Received(1).SendBadFileFailed(file.FileLocation, file.UploadTime, expectedBadFileType);
        donorImportEvents.DidNotReceiveWithAnyArgs().SendFileCompleted(default, default, default, default, default, default);
    }

    [Test]
    public async Task ImportDonorFile_WhenFileIsDuplicate_SendsNoEvent()
    {
        var file = DonorImportFileBuilder.NewWithoutContents.Build();
        donorImportFileHistoryService.RegisterStartOfDonorImport(file)
            .ThrowsAsync(new DuplicateDonorFileImportException(fixture.Create<string>(), fixture.Create<string>()));

        await donorFileImporter.ImportDonorFile(file);

        donorImportEvents.DidNotReceiveWithAnyArgs().SendBadFileFailed(default, default, default);
        donorImportEvents.DidNotReceiveWithAnyArgs().SendFileCompleted(default, default, default, default, default, default);
    }

    [Test]
    public async Task ImportDonorFile_WhenUnexpectedErrorOccurs_RethrowsAndSendsNoEvent()
    {
        var file = DonorImportFileBuilder.NewWithoutContents.Build();
        var exception = new InvalidOperationException(fixture.Create<string>());
        lazilyParsingDonorFile.ReadUpdateMode().Throws(exception);

        var act = () => donorFileImporter.ImportDonorFile(file);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(exception);
        donorImportEvents.DidNotReceiveWithAnyArgs().SendBadFileFailed(default, default, default);
        donorImportEvents.DidNotReceiveWithAnyArgs().SendFileCompleted(default, default, default, default, default, default);
        donorImportEvents.DidNotReceiveWithAnyArgs().SendFileDeadLettered(default, default);
    }

    [Test]
    public async Task ImportDonorFile_WhenSuccessMessageFails_RethrowsAndSendsNoCompletedEvent()
    {
        var file = DonorImportFileBuilder.NewWithoutContents.Build();
        var exception = new InvalidOperationException(fixture.Create<string>());
        SetUpDonorsInFile(file, skippedDonorCount: 0, validDonorCount: fixture.Create<int>(), invalidDonorCount: fixture.Create<int>());
        donorImportMessageSender.SendSuccessMessage(default, default, default).ThrowsAsyncForAnyArgs(exception);

        var act = () => donorFileImporter.ImportDonorFile(file);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(exception);
        donorImportEvents.DidNotReceiveWithAnyArgs().SendFileCompleted(default, default, default, default, default, default);
    }

    [Test]
    public async Task HandleDeadLetteredFile_SendsDeadLetteredFailureMessageAndFailedEvent()
    {
        var fileLocation = fixture.Create<string>();
        var uploadTime = fixture.Create<DateTime>();

        await donorFileImporter.HandleDeadLetteredFile(fileLocation, uploadTime);

        await donorImportMessageSender.Received(1).SendFailureMessage(fileLocation, ImportFailureReason.RequestDeadlettered, string.Empty);
        donorImportEvents.Received(1).SendFileDeadLettered(fileLocation, uploadTime);
    }

    /// <summary>
    /// The file has the donors that an earlier attempt imported, then the valid and the invalid donors of this attempt, all in one batch.
    /// </summary>
    private void SetUpDonorsInFile(DonorImportFile file, int skippedDonorCount, int validDonorCount, int invalidDonorCount)
    {
        var skippedDonors = DonorUpdateBuilder.New.Build(skippedDonorCount).ToList();
        var validDonors = DonorUpdateBuilder.New.Build(validDonorCount).ToList();
        var invalidDonors = DonorUpdateBuilder.New.Build(invalidDonorCount)
            .Select(donor => new SearchableDonorValidationResult { DonorUpdate = donor })
            .ToList();

        lazilyParsingDonorFile.ReadUpdateMode().Returns(UpdateMode.Differential);
        lazilyParsingDonorFile.ReadLazyDonorUpdates()
            .Returns(skippedDonors.Concat(validDonors).Concat(invalidDonors.Select(result => result.DonorUpdate)));
        donorUpdateCategoriser.Categorise(Arg.Any<IEnumerable<DonorUpdate>>(), file.FileLocation)
            .Returns(new DonorUpdateCategoriserResults { ValidDonors = validDonors, InvalidDonors = invalidDonors });
        donorLogService.FilterDonorUpdatesBasedOnUpdateTime(Arg.Any<IEnumerable<DonorUpdate>>(), file.UploadTime)
            .Returns(validDonors.ToAsyncEnumerable());
    }
}
