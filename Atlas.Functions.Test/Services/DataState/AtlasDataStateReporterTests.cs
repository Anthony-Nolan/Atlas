using System.Globalization;
using Atlas.Common.ApplicationInsights;
using Atlas.Functions.Services.DataState;
using Atlas.HlaMetadataDictionary.ExternalInterface;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using Atlas.MatchPrediction.Data.Repositories;
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface;
using AutoFixture;
using AwesomeAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;

namespace Atlas.Functions.Test.Services.DataState;

[TestFixture]
internal class AtlasDataStateReporterTests
{
    private Fixture fixture = null!;
    private IDataRefreshHistoryRepository dataRefreshHistoryRepository = null!;
    private IMacImporter macImporter = null!;
    private IHaplotypeFrequencySetRepository haplotypeFrequencySetRepository = null!;
    private IHlaMetadataDictionaryFactory hlaMetadataDictionaryFactory = null!;
    private IHlaMetadataDictionary hlaMetadataDictionary = null!;
    private IAtlasLogger logger = null!;
    private AtlasDataStateReporter reporter = null!;

    private int sentEventCount;
    private string? sentName;
    private LogLevel? sentLevel;
    private Dictionary<string, string>? sentProps;
    private Dictionary<string, double>? sentMetrics;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        dataRefreshHistoryRepository = Substitute.For<IDataRefreshHistoryRepository>();
        macImporter = Substitute.For<IMacImporter>();
        haplotypeFrequencySetRepository = Substitute.For<IHaplotypeFrequencySetRepository>();
        hlaMetadataDictionaryFactory = Substitute.For<IHlaMetadataDictionaryFactory>();
        hlaMetadataDictionary = Substitute.For<IHlaMetadataDictionary>();
        logger = Substitute.For<IAtlasLogger>();

        hlaMetadataDictionaryFactory.BuildDictionary(Arg.Any<string>()).Returns(hlaMetadataDictionary);

        sentEventCount = 0;
        sentName = null;
        sentLevel = null;
        sentProps = null;
        sentMetrics = null;
        logger.SendEvent(
            Arg.Do<string>(name =>
            {
                sentEventCount++;
                sentName = name;
            }),
            Arg.Do<LogLevel>(level => sentLevel = level),
            Arg.Do<Dictionary<string, string>>(props => sentProps = props),
            Arg.Do<Dictionary<string, double>>(metrics => sentMetrics = metrics));

        reporter = new AtlasDataStateReporter(
            dataRefreshHistoryRepository,
            macImporter,
            haplotypeFrequencySetRepository,
            hlaMetadataDictionaryFactory,
            logger);
    }

    [Test]
    public async Task SendDataState_SendsTheDataStateEventWithOnlyTheDataStateProperties()
    {
        var record = ASuccessfulRecord(nameof(TransientDatabase.DatabaseB));
        var latestPublishedVersion = fixture.Create<string>();
        var lastMacImport = UtcTime();
        var lastSetImport = UtcTime();
        dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync().Returns(record);
        hlaMetadataDictionary.GetLatestStableHlaNomenclatureVersion().Returns(latestPublishedVersion);
        macImporter.GetLastSuccessfulImportTime().Returns(lastMacImport);
        haplotypeFrequencySetRepository.GetLatestActiveSetDateTimeAdded().Returns(lastSetImport);

        await reporter.SendDataState();

        sentName.Should().Be("Atlas data state");
        sentLevel.Should().Be(LogLevel.Info);
        sentProps.Should().BeEquivalentTo(new Dictionary<string, string>
        {
            { "ActiveDatabase", "B" },
            { "DataRefreshRecordId", record.Id.ToString(CultureInfo.InvariantCulture) },
            { "HlaNomenclatureVersion", record.HlaNomenclatureVersion },
            { "LastSuccessfulDataRefreshUtc", RoundTrip(DateTime.SpecifyKind(record.RefreshEndUtc!.Value, DateTimeKind.Utc)) },
            { "LatestPublishedHlaNomenclatureVersion", latestPublishedVersion },
            { "LastSuccessfulMacImportUtc", RoundTrip(lastMacImport.UtcDateTime) },
            { "LastHaplotypeFrequencySetImportUtc", RoundTrip(lastSetImport.UtcDateTime) }
        });
        sentMetrics.Should().BeNullOrEmpty();
    }

    [TestCase(nameof(TransientDatabase.DatabaseA), "A")]
    [TestCase(nameof(TransientDatabase.DatabaseB), "B")]
    public async Task SendDataState_SendsTheActiveDatabaseAsAOrB(string database, string expectedActiveDatabase)
    {
        dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync().Returns(ASuccessfulRecord(database));

        await reporter.SendDataState();

        sentProps!["ActiveDatabase"].Should().Be(expectedActiveDatabase);
    }

    [Test]
    public async Task SendDataState_WithRefreshEndOfUnspecifiedKind_SendsItAsUtc()
    {
        var record = ASuccessfulRecord(nameof(TransientDatabase.DatabaseA));
        record.RefreshEndUtc = DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Unspecified);
        dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync().Returns(record);

        await reporter.SendDataState();

        var expected = new DateTime(record.RefreshEndUtc.Value.Ticks, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);
        sentProps!["LastSuccessfulDataRefreshUtc"].Should().EndWith("Z").And.Be(expected);
    }

    [Test]
    public async Task SendDataState_SendsTheMacAndFrequencySetTimesInUtc()
    {
        var lastMacImport = new DateTimeOffset(DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Unspecified), TimeSpan.FromHours(2));
        var lastSetImport = new DateTimeOffset(DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Unspecified), TimeSpan.FromHours(-5));
        macImporter.GetLastSuccessfulImportTime().Returns(lastMacImport);
        haplotypeFrequencySetRepository.GetLatestActiveSetDateTimeAdded().Returns(lastSetImport);

        await reporter.SendDataState();

        sentProps!["LastSuccessfulMacImportUtc"].Should().EndWith("Z").And.Be(RoundTrip(lastMacImport.UtcDateTime));
        sentProps["LastHaplotypeFrequencySetImportUtc"].Should().EndWith("Z").And.Be(RoundTrip(lastSetImport.UtcDateTime));
    }

    [Test]
    public async Task SendDataState_WithNoSuccessfulRefresh_LeavesOutTheRefreshValuesAndDoesNotReadTheLatestVersion()
    {
        dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync().Returns((DataRefreshRecord?)null);
        macImporter.GetLastSuccessfulImportTime().Returns(UtcTime());
        haplotypeFrequencySetRepository.GetLatestActiveSetDateTimeAdded().Returns(UtcTime());

        await reporter.SendDataState();

        sentEventCount.Should().Be(1);
        sentProps!.Keys.Should().BeEquivalentTo("LastSuccessfulMacImportUtc", "LastHaplotypeFrequencySetImportUtc");
        hlaMetadataDictionaryFactory.DidNotReceiveWithAnyArgs().BuildDictionary(default!);
    }

    [Test]
    public async Task SendDataState_WhenTheLatestVersionCannotBeRead_SendsTheEventWithoutItAndLogsAWarning()
    {
        var exception = new HttpRequestException(fixture.Create<string>());
        dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync().Returns(ASuccessfulRecord(nameof(TransientDatabase.DatabaseA)));
        hlaMetadataDictionary.GetLatestStableHlaNomenclatureVersion().Throws(exception);

        await reporter.SendDataState();

        sentEventCount.Should().Be(1);
        sentProps.Should().NotContainKey("LatestPublishedHlaNomenclatureVersion")
            .And.ContainKeys("ActiveDatabase", "DataRefreshRecordId", "HlaNomenclatureVersion", "LastSuccessfulDataRefreshUtc");
        logger.Received(1).SendException(exception, LogLevel.Warn, Arg.Any<Dictionary<string, string>>());
    }

    [Test]
    public async Task SendDataState_WithNoMacImportAndNoActiveSet_LeavesTheirTimesOut()
    {
        dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync().Returns(ASuccessfulRecord(nameof(TransientDatabase.DatabaseA)));
        macImporter.GetLastSuccessfulImportTime().Returns((DateTimeOffset?)null);
        haplotypeFrequencySetRepository.GetLatestActiveSetDateTimeAdded().Returns((DateTimeOffset?)null);

        await reporter.SendDataState();

        sentEventCount.Should().Be(1);
        sentProps.Should().NotContainKey("LastSuccessfulMacImportUtc").And.NotContainKey("LastHaplotypeFrequencySetImportUtc");
    }

    [TestCase(nameof(IDataRefreshHistoryRepository))]
    [TestCase(nameof(IMacImporter))]
    [TestCase(nameof(IHaplotypeFrequencySetRepository))]
    public async Task SendDataState_WhenAStoreCannotBeRead_ThrowsAndSendsNoEvent(string failedStore)
    {
        var exception = new InvalidOperationException(fixture.Create<string>());
        switch (failedStore)
        {
            case nameof(IDataRefreshHistoryRepository):
                dataRefreshHistoryRepository.GetLastSuccessfulRecordAsync().ThrowsAsync(exception);
                break;
            case nameof(IMacImporter):
                macImporter.GetLastSuccessfulImportTime().ThrowsAsync(exception);
                break;
            case nameof(IHaplotypeFrequencySetRepository):
                haplotypeFrequencySetRepository.GetLatestActiveSetDateTimeAdded().ThrowsAsync(exception);
                break;
        }

        var act = () => reporter.SendDataState();

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(exception);
        sentEventCount.Should().Be(0);
    }

    private DataRefreshRecord ASuccessfulRecord(string database) => new()
    {
        Id = fixture.Create<int>(),
        Database = database,
        HlaNomenclatureVersion = fixture.Create<string>(),
        RefreshEndUtc = DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Unspecified),
        WasSuccessful = true
    };

    private DateTimeOffset UtcTime() => new(DateTime.SpecifyKind(fixture.Create<DateTime>(), DateTimeKind.Utc));

    private static string RoundTrip(DateTime utcTime) => utcTime.ToString("O", CultureInfo.InvariantCulture);
}
