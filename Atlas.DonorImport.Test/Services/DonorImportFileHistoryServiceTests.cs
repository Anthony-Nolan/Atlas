using System;
using System.Threading.Tasks;
using Atlas.Client.Models.SupportMessages;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Notifications;
using Atlas.DonorImport.ApplicationInsights;
using Atlas.DonorImport.Data.Models;
using Atlas.DonorImport.Data.Repositories;
using Atlas.DonorImport.ExternalInterface.Settings;
using Atlas.DonorImport.Services;
using AutoFixture;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.DonorImport.Test.Services;

[TestFixture]
public class DonorImportFileHistoryServiceTests
{
    private const int HoursToCheckStalledFiles = 2;

    private Fixture fixture;
    private IDonorImportHistoryRepository repository;
    private INotificationSender notificationSender;
    private IDonorImportEvents donorImportEvents;
    private FakeTimeProvider timeProvider;
    private DonorImportFileHistoryService historyService;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        repository = Substitute.For<IDonorImportHistoryRepository>();
        notificationSender = Substitute.For<INotificationSender>();
        donorImportEvents = Substitute.For<IDonorImportEvents>();
        timeProvider = new FakeTimeProvider(fixture.Create<DateTimeOffset>());

        historyService = new DonorImportFileHistoryService(
            repository,
            notificationSender,
            new DonorImportSettings { HoursToCheckStalledFiles = HoursToCheckStalledFiles },
            Substitute.For<IAtlasLogger>(),
            donorImportEvents,
            timeProvider);
    }

    [Test]
    public async Task SendNotificationForStalledImports_ForEachLongRunningFile_SendsStalledEventWithTimeInProgress()
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var timesInProgress = new[]
        {
            TimeSpan.FromHours(HoursToCheckStalledFiles) + TimeSpan.FromMilliseconds(fixture.Create<int>()),
            TimeSpan.FromHours(HoursToCheckStalledFiles) + TimeSpan.FromMilliseconds(fixture.Create<int>())
        };
        var records = new[] { LongRunningFile(now - timesInProgress[0]), LongRunningFile(now - timesInProgress[1]) };
        repository.GetLongRunningFiles(TimeSpan.FromHours(HoursToCheckStalledFiles)).Returns(records);

        await historyService.SendNotificationForStalledImports();

        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            await repository.Received(1).UpdateDonorImportState(record.Filename, record.UploadTime, DonorImportState.Stalled);
            donorImportEvents.Received(1).SendFileStalled(record.Filename, record.UploadTime, timesInProgress[i]);
            await notificationSender.Received(1).SendAlert(
                "Long running Donor Import File Found",
                Arg.Is<string>(description => description.Contains(record.Filename)),
                Priority.Medium,
                nameof(DonorImportFileHistoryService));
        }
    }

    [Test]
    public async Task SendNotificationForStalledImports_WithNoLongRunningFile_SendsNoEvent()
    {
        repository.GetLongRunningFiles(default).ReturnsForAnyArgs(Array.Empty<DonorImportHistoryRecord>());

        await historyService.SendNotificationForStalledImports();

        donorImportEvents.DidNotReceiveWithAnyArgs().SendFileStalled(default, default, default);
    }

    /// <summary>
    /// A record as SQL returns it: Dapper reads <c>datetime2</c> with no kind.
    /// </summary>
    private DonorImportHistoryRecord LongRunningFile(DateTime importBegin) => new()
    {
        Filename = fixture.Create<string>(),
        UploadTime = DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Unspecified),
        FileState = DonorImportState.Started,
        ImportBegin = DateTime.SpecifyKind(importBegin, DateTimeKind.Unspecified)
    };
}
