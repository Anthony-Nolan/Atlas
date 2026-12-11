using Atlas.Common.Test.SharedTestHelpers;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.MultipleAlleleCodeDictionary.AzureStorage.Repositories;
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface;
using Atlas.MultipleAlleleCodeDictionary.Services.MacImport;
using Atlas.MultipleAlleleCodeDictionary.Test.TestHelpers.Builders;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Atlas.MultipleAlleleCodeDictionary.Test.Integration.IntegrationTests;

[TestFixture]
internal class MacImportTests
{
    private IMacImporter macImporter;

    private IMacCodeDownloader mockDownloader;
    private IMacRepository macRepository;

    [SetUp]
    public void SetUp()
    {
        TestStackTraceHelper.CatchAndRethrowWithStackTraceInExceptionMessage(() =>
        {
            macImporter = DependencyInjection.DependencyInjection.Provider.GetService<IMacImporter>();
            mockDownloader = DependencyInjection.DependencyInjection.Provider.GetService<IMacCodeDownloader>();
            macRepository = DependencyInjection.DependencyInjection.Provider.GetService<IMacRepository>();
        });
    }

    [TearDown]
    public async Task TearDown()
    {
        await macRepository.TruncateMacTable();
    }

    [Test]
    public async Task ImportMacs_InsertsAllMacs()
    {
        const int numberOfMacs = 3;
        var macs = MacBuilder.New.Build(numberOfMacs);
        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(macs));

        await macImporter.ImportLatestMacs();

        var importedMacs = await macRepository.GetAllMacs();
        importedMacs.Count().Should().Be(numberOfMacs);
    }
        
    [Test]
    public async Task ImportMacs_WithMoreThanOneBatchOfMacs_InsertsAllMacs()
    {
        // Max batch size for inserting to cloud storage is 100, so regardless of the batch size this will always be >1 batch
        const int numberOfMacs = 101;
        var macs = MacBuilder.New.Build(numberOfMacs);
        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(macs));

        await macImporter.ImportLatestMacs();

        var importedMacs = await macRepository.GetAllMacs();
        importedMacs.Count().Should().Be(numberOfMacs);
    }

    [Test]
    public async Task ImportMacs_WithExistingMacs_InsertsNewMacs()
    {
        const int numberOfMacs = 2;
        var macs = MacBuilder.New.Build(numberOfMacs).ToList();
        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(macs));
        await macImporter.ImportLatestMacs();

        const int numberOfNewMacs = 2;
        var newMacs = MacBuilder.New.Build(numberOfNewMacs).ToList();
        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(macs.Concat(newMacs)));
        await macImporter.ImportLatestMacs();

        var importedMacs = await macRepository.GetAllMacs();
        importedMacs.Count().Should().Be(numberOfMacs + numberOfNewMacs);
    }
        
    [Test]
    public async Task ImportMacs_WithNoNewMacs_DoesNotInsertAnyMacs()
    {
        const int numberOfMacs = 2;
        var macs = MacBuilder.New.Build(numberOfMacs).ToList();
        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(macs));
        await macImporter.ImportLatestMacs();

        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(macs));
        await macImporter.ImportLatestMacs();

        var importedMacs = await macRepository.GetAllMacs();
        importedMacs.Count().Should().Be(numberOfMacs);
    }

    [Test]
    public async Task ImportMacs_WithMacsOfDifferentLength_DoesNotReImportAnyMacs()
    {
        var shorterEarlyMac = MacBuilder.New.With(m => m.Code, "AA").Build();
        var shorterLateMac = MacBuilder.New.With(m => m.Code, "ZZ").Build();
        var longerEarlyMac = MacBuilder.New.With(m => m.Code, "AAA").Build();
        var longerLateMac = MacBuilder.New.With(m => m.Code, "AAZ").Build();

        mockDownloader.DownloadAndUnzipStream().Returns(
            MacSourceFileBuilder.BuildMacFile(shorterEarlyMac, shorterLateMac, longerEarlyMac));
        await macImporter.ImportLatestMacs();

        mockDownloader.DownloadAndUnzipStream().Returns(
            MacSourceFileBuilder.BuildMacFile(shorterEarlyMac, shorterLateMac, longerEarlyMac, longerLateMac));
        await macImporter.ImportLatestMacs();

        var importedMacs = await macRepository.GetAllMacs();
        importedMacs.Count().Should().Be(4);
    }

    [Test]
    public async Task GetLastSuccessfulImportTime_BeforeAnImport_ReturnsNull()
    {
        var lastSuccessfulImportTime = await macImporter.GetLastSuccessfulImportTime();

        lastSuccessfulImportTime.Should().BeNull();
    }

    [Test]
    public async Task GetLastSuccessfulImportTime_AfterAnImport_ReturnsTheTimeOfTheImport()
    {
        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(MacBuilder.New.Build(2)));

        var beforeTheImport = DateTimeOffset.UtcNow;
        await macImporter.ImportLatestMacs();
        var afterTheImport = DateTimeOffset.UtcNow;

        var lastSuccessfulImportTime = await macImporter.GetLastSuccessfulImportTime();

        lastSuccessfulImportTime.Should().BeOnOrAfter(beforeTheImport.Add(-ClockTolerance))
            .And.BeOnOrBefore(afterTheImport.Add(ClockTolerance));
    }

    [Test]
    public async Task GetLastSuccessfulImportTime_AfterAnImportWithNoNewMacs_ReturnsALaterTimeThanTheImportBefore()
    {
        var macs = MacBuilder.New.Build(2).ToList();
        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(macs));
        await macImporter.ImportLatestMacs();
        var timeOfTheFirstImport = await macImporter.GetLastSuccessfulImportTime();

        // The storage server sets the timestamp in milliseconds or less: the wait gives the second write a later one.
        await Task.Delay(TimeSpan.FromMilliseconds(50));
        mockDownloader.DownloadAndUnzipStream().Returns(MacSourceFileBuilder.BuildMacFile(macs));
        await macImporter.ImportLatestMacs();

        var lastSuccessfulImportTime = await macImporter.GetLastSuccessfulImportTime();

        timeOfTheFirstImport.Should().NotBeNull();
        lastSuccessfulImportTime.Should().BeAfter(timeOfTheFirstImport.Value);
    }

    /// <summary>The storage server sets the timestamp with its own clock.</summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(5);
}