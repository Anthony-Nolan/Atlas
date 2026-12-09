using System;
using System.Linq;
using System.Threading.Tasks;
using Atlas.Common.Test.SharedTestHelpers;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.DonorImport.Data.Models;
using Atlas.DonorImport.Data.Repositories;
using Atlas.DonorImport.Services.DonorCounts;
using Atlas.DonorImport.Test.Integration.TestHelpers;
using Atlas.DonorImport.Test.TestHelpers.Builders;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Atlas.DonorImport.Test.Integration.IntegrationTests.Reading;

[TestFixture]
internal class DonorCountTests
{
    private IDonorImportRepository donorImportRepository;
    private IDonorReadRepository donorReadRepository;
    private ISearchableDonorCountRecorder searchableDonorCountRecorder;
    private ISearchableDonorCountRepository searchableDonorCountRepository;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        TestStackTraceHelper.CatchAndRethrowWithStackTraceInExceptionMessage(() =>
        {
            donorImportRepository = DependencyInjection.DependencyInjection.Provider.GetService<IDonorImportRepository>();
            donorReadRepository = DependencyInjection.DependencyInjection.Provider.GetService<IDonorReadRepository>();
            searchableDonorCountRecorder = DependencyInjection.DependencyInjection.Provider.GetService<ISearchableDonorCountRecorder>();
            searchableDonorCountRepository = DependencyInjection.DependencyInjection.Provider.GetService<ISearchableDonorCountRepository>();
        });
    }

    [TearDown]
    public void TearDown()
    {
        TestStackTraceHelper.CatchAndRethrowWithStackTraceInExceptionMessage(DatabaseManager.ClearDatabases);
    }

    [Test]
    public async Task GetDonorCountsByRegistryAndType_ReturnsCountOfEachRegistryAndDonorType()
    {
        var nextId = 1;
        Donor NewDonor(string registryCode, DatabaseDonorType donorType)
        {
            var id = nextId++;
            return DatabaseDonorBuilder.WithPropValuesBasedOnId(id, donorType).With(d => d.RegistryCode, registryCode).Build();
        }

        var donors = Enumerable.Range(0, 3).Select(_ => NewDonor("REG1", DatabaseDonorType.Adult))
            .Concat(Enumerable.Range(0, 2).Select(_ => NewDonor("REG1", DatabaseDonorType.Cord)))
            .Concat(Enumerable.Range(0, 1).Select(_ => NewDonor("REG2", DatabaseDonorType.Adult)))
            .ToList();
        await donorImportRepository.InsertDonorBatch(donors);

        var counts = await donorReadRepository.GetDonorCountsByRegistryAndType();

        counts.Select(c => (c.RegistryCode, c.DonorType, c.DonorCount)).Should().BeEquivalentTo(new[]
        {
            ("REG1", DatabaseDonorType.Adult, 3L),
            ("REG1", DatabaseDonorType.Cord, 2L),
            ("REG2", DatabaseDonorType.Adult, 1L)
        });
    }

    [Test]
    public async Task GetDonorCountsByRegistryAndType_WithNoDonors_ReturnsNoCounts()
    {
        var counts = await donorReadRepository.GetDonorCountsByRegistryAndType();

        counts.Should().BeEmpty();
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WithDonors_RunsWithRegisteredServices()
    {
        await donorImportRepository.InsertDonorBatch(new[]
        {
            DatabaseDonorBuilder.WithPropValuesBasedOnId(1, DatabaseDonorType.Adult).Build(),
            DatabaseDonorBuilder.WithPropValuesBasedOnId(2, DatabaseDonorType.Cord).Build()
        });

        await searchableDonorCountRecorder.Invoking(r => r.RecordSearchableDonorCounts()).Should().NotThrowAsync();
    }

    [Test]
    public async Task ReplaceRecordedCounts_ReplacesAllStoredCounts()
    {
        var recordedAt = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        await searchableDonorCountRepository.ReplaceRecordedCounts(new[]
        {
            new SearchableDonorCount { RegistryCode = "REG1", DonorType = DatabaseDonorType.Adult, DonorCount = 3, RecordedAt = recordedAt },
            new SearchableDonorCount { RegistryCode = "REG2", DonorType = DatabaseDonorType.Cord, DonorCount = 1, RecordedAt = recordedAt }
        });
        var nextRecordedAt = recordedAt.AddHours(1);
        var nextCounts = new[]
        {
            new SearchableDonorCount { RegistryCode = "REG1", DonorType = DatabaseDonorType.Adult, DonorCount = 0, RecordedAt = nextRecordedAt },
            new SearchableDonorCount { RegistryCode = "REG3", DonorType = DatabaseDonorType.Adult, DonorCount = 7, RecordedAt = nextRecordedAt }
        };

        await searchableDonorCountRepository.ReplaceRecordedCounts(nextCounts);

        var stored = await searchableDonorCountRepository.GetLastRecordedCounts();
        stored.Should().BeEquivalentTo(nextCounts);
    }

    [Test]
    public async Task RecordSearchableDonorCounts_WhenAllDonorsOfRegistryAreDeleted_StoresZeroForIt()
    {
        await donorImportRepository.InsertDonorBatch(new[]
        {
            DatabaseDonorBuilder.WithPropValuesBasedOnId(1, DatabaseDonorType.Adult).With(d => d.RegistryCode, "REG1").Build(),
            DatabaseDonorBuilder.WithPropValuesBasedOnId(2, DatabaseDonorType.Adult).With(d => d.RegistryCode, "REG2").Build()
        });
        await searchableDonorCountRecorder.RecordSearchableDonorCounts();
        var reg2AtlasId = (await donorReadRepository.GetDonorIdsByExternalDonorCodes(new[] { $"#2{nameof(Donor.ExternalDonorCode)}" }))
            .Single().Value;
        await donorImportRepository.DeleteDonorBatch(new() { reg2AtlasId });

        await searchableDonorCountRecorder.RecordSearchableDonorCounts();

        var stored = await searchableDonorCountRepository.GetLastRecordedCounts();
        stored.Select(c => (c.RegistryCode, c.DonorType, c.DonorCount)).Should().BeEquivalentTo(new[]
        {
            ("REG1", DatabaseDonorType.Adult, 1L),
            ("REG2", DatabaseDonorType.Adult, 0L)
        });
    }
}
