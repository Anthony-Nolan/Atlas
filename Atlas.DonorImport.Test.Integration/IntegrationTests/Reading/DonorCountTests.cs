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

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        TestStackTraceHelper.CatchAndRethrowWithStackTraceInExceptionMessage(() =>
        {
            donorImportRepository = DependencyInjection.DependencyInjection.Provider.GetService<IDonorImportRepository>();
            donorReadRepository = DependencyInjection.DependencyInjection.Provider.GetService<IDonorReadRepository>();
            searchableDonorCountRecorder = DependencyInjection.DependencyInjection.Provider.GetService<ISearchableDonorCountRecorder>();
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
}
