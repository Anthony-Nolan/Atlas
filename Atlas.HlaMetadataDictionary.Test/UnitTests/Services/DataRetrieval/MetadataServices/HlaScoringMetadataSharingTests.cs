using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Caching;
using Atlas.Common.GeneticData.Hla.Models;
using Atlas.Common.GeneticData.Hla.Services;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.HLATypings;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata;
using Atlas.HlaMetadataDictionary.ExternalInterface.Models.Metadata.ScoringMetadata;
using Atlas.HlaMetadataDictionary.ExternalInterface.Settings;
using Atlas.HlaMetadataDictionary.InternalModels.MetadataTableRows;
using Atlas.HlaMetadataDictionary.Repositories;
using Atlas.HlaMetadataDictionary.Repositories.AzureStorage;
using Atlas.HlaMetadataDictionary.Repositories.MetadataRepositories;
using Atlas.HlaMetadataDictionary.Services.DataRetrieval;
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface;
using AutoFixture;
using AwesomeAssertions;
using Azure;
using Azure.Data.Tables;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.HlaMetadataDictionary.Test.UnitTests.Services.DataRetrieval.MetadataServices;

/// <summary>
/// The scoring metadata of a row is kept on the row, in the whole-table cache of the repository. So lookups that use the
/// same row must share its objects, until the cache of its version is invalidated. These tests use the real repository,
/// because the sharing needs it to give the same row to each lookup.
/// </summary>
[TestFixture]
internal class HlaScoringMetadataSharingTests
{
    private const string Version = "3650";
    private const string Allele = "01:01:01:01";
    private const string OtherAllele = "01:02:01:01";
    private const string AlleleString = Allele + "/" + OtherAllele;
    private const string Table = "Scoring";
    private const string TableAfterRecreation = "ScoringAfterRecreation";

    private Fixture fixture;
    private ITableReferenceRepository tableReferenceRepository;
    private ITableClientFactory tableFactory;
    private IPersistentCacheProvider cacheProvider;
    private HlaScoringMetadataRepository repository;
    private HlaScoringMetadataService service;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
        tableReferenceRepository = Substitute.For<ITableReferenceRepository>();
        tableFactory = Substitute.For<ITableClientFactory>();
        cacheProvider = AppCacheBuilder.NewPersistentCacheProvider();

        repository = new HlaScoringMetadataRepository(tableFactory, tableReferenceRepository, cacheProvider, Substitute.For<IAtlasLogger>());

        var categorisationService = Substitute.For<IHlaCategorisationService>();
        categorisationService.GetHlaTypingCategory(Allele).Returns(HlaTypingCategory.Allele);
        categorisationService.GetHlaTypingCategory(AlleleString).Returns(HlaTypingCategory.AlleleStringOfNames);

        var alleleNamesExtractor = Substitute.For<IAlleleNamesExtractor>();
        alleleNamesExtractor.GetAlleleNamesFromAlleleString(AlleleString).Returns(new[] { Allele, OtherAllele });

        service = new HlaScoringMetadataService(
            repository,
            Substitute.For<IAlleleNamesMetadataService>(),
            categorisationService,
            alleleNamesExtractor,
            Substitute.For<IMacDictionary>(),
            Substitute.For<IAlleleGroupExpander>(),
            cacheProvider,
            new HlaMetadataDictionarySettings());
    }

    [Test]
    public async Task GetHlaMetadata_ForAnAlleleAndAnAlleleStringThatContainsIt_SharesTheObjectsOfTheRow()
    {
        var table = TableHolding(ScoringRow(Allele), ScoringRow(OtherAllele));
        tableFactory.GetTable(Table).Returns(table);
        tableReferenceRepository.GetCurrentTableReference(Arg.Any<string>()).Returns(Table);
        await repository.LoadDataIntoMemory(Version);

        var alleleResult = await service.GetHlaMetadata(Locus.A, Allele, Version);
        var alleleStringResult = await service.GetHlaMetadata(Locus.A, AlleleString, Version);

        alleleStringResult.HlaScoringInfo.MatchingSerologies.First()
            .Should().BeSameAs(alleleResult.HlaScoringInfo.MatchingSerologies.Single());
    }

    [Test]
    public async Task GetHlaMetadata_AfterARecreationElsewhereAndInvalidation_GivesNewObjectsFromTheNewTable()
    {
        var pGroupBefore = fixture.Create<string>();
        var pGroupAfter = fixture.Create<string>();
        var tableBefore = TableHolding(ScoringRow(Allele, pGroupBefore));
        var tableAfter = TableHolding(ScoringRow(Allele, pGroupAfter));
        tableFactory.GetTable(Table).Returns(tableBefore);
        tableFactory.GetTable(TableAfterRecreation).Returns(tableAfter);

        tableReferenceRepository.GetCurrentTableReference(Arg.Any<string>()).Returns(Table);
        await repository.LoadDataIntoMemory(Version);
        var resultBefore = await service.GetHlaMetadata(Locus.A, Allele, Version);

        tableReferenceRepository.GetCurrentTableReference(Arg.Any<string>()).Returns(TableAfterRecreation);
        cacheProvider.RemoveWhere(key => HlaVersionedCacheKey.Matches(key, Version));
        await repository.LoadDataIntoMemory(Version);
        var resultAfter = await service.GetHlaMetadata(Locus.A, Allele, Version);

        resultBefore.HlaScoringInfo.MatchingPGroups.Should().Equal(pGroupBefore);
        resultAfter.HlaScoringInfo.MatchingPGroups.Should().Equal(new[] { pGroupAfter },
            "after invalidation the shared objects of the old table must not be given again");
        resultAfter.Should().NotBeSameAs(resultBefore);
    }

    private TableEntity ScoringRow(string alleleName, string pGroup = null)
    {
        var serology = new SerologyEntry(fixture.Create<string>(), fixture.Create<SerologySubtype>(), fixture.Create<bool>());
        var scoringInfo = new SingleAlleleScoringInfo(
            alleleName,
            AlleleTypingStatus.GetDefaultStatus(),
            pGroup ?? fixture.Create<string>(),
            fixture.Create<string>(),
            new[] { serology });

        return new HlaMetadataTableRow(new HlaScoringMetadata(Locus.A, alleleName, scoringInfo, TypingMethod.Molecular)).ToTableEntity();
    }

    private static TableClient TableHolding(params TableEntity[] rows)
    {
        var table = Substitute.For<TableClient>();
        table.QueryAsync(
                Arg.Any<Expression<Func<TableEntity, bool>>>(),
                Arg.Any<int?>(),
                Arg.Any<IEnumerable<string>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => AsyncPageable<TableEntity>.FromPages(new[]
            {
                Page<TableEntity>.FromValues(rows, null, Substitute.For<Response>())
            }));
        return table;
    }
}
