using System.Linq;
using Atlas.DonorImport.Exceptions;
using Atlas.DonorImport.FileSchema.Models;
using Atlas.DonorImport.Services;
using Atlas.DonorImport.Test.TestHelpers.Builders;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using EnumStringValues;
using AwesomeAssertions;
using NUnit.Framework;

namespace Atlas.DonorImport.Test.Services;

[TestFixture]
internal class DonorImportFileParserTests
{
    private IDonorImportFileParser donorImportFileParser;

    [SetUp]
    public void SetUp()
    {
        donorImportFileParser = new DonorImportFileParser();
    }

    [Test]
    public void ImportDonorFile_ProcessesAllDonors()
    {
        const int donorCount = 100;
        var fileStream = DonorImportFileContentsBuilder.New.WithDonorCount(donorCount).Build().ToStream();

        var donors = donorImportFileParser.PrepareToLazilyParseDonorUpdates(fileStream).ReadLazyDonorUpdates().ToList();

        donors.Should().HaveCount(donorCount);
    }

    [Test]
    public void ImportDonorFile_FullModeWithAdditionsOnly_DoesNotThrow()
    {
        var donors =
            DonorUpdateBuilder.New
                .With(donor => donor.ChangeType, ImportDonorChangeType.Create)
                .Build(10);
        var fileStream = DonorImportFileContentsBuilder.New
            .With(file => file.updateMode, UpdateMode.Full)
            .WithDonors(donors.ToArray())
            .Build().ToStream();

        var lazyParsedDonors = donorImportFileParser.PrepareToLazilyParseDonorUpdates(fileStream).ReadLazyDonorUpdates();

        lazyParsedDonors.Invoking(lazyDonors => lazyDonors.ToList()).Should().NotThrow();
    }

    [Test]
    public void ImportDonorFile_FullModeWithUpsertsOnly_DoesNotThrow()
    {
        var donors =
            DonorUpdateBuilder.New
                .With(donor => donor.ChangeType, ImportDonorChangeType.Upsert)
                .Build(10);
        var fileStream = DonorImportFileContentsBuilder.New
            .With(file => file.updateMode, UpdateMode.Full)
            .WithDonors(donors.ToArray())
            .Build().ToStream();

        var lazyParsedDonors = donorImportFileParser.PrepareToLazilyParseDonorUpdates(fileStream).ReadLazyDonorUpdates();

        lazyParsedDonors.Invoking(lazyDonors => lazyDonors.ToList()).Should().NotThrow();
    }

    [Test]
    public void ImportDonorFile_FullModeWithNonAdditions_Throws()
    {
        var variedDonors =
            DonorUpdateBuilder.New
                .WithSequence(donor => donor.ChangeType, EnumExtensions.EnumerateValues<ImportDonorChangeType>())
                .Build(10);
        var fileStream = DonorImportFileContentsBuilder.New
            .With(file => file.updateMode, UpdateMode.Full)
            .WithDonors(variedDonors.ToArray())
            .Build().ToStream();

        var lazyParsedDonors = donorImportFileParser.PrepareToLazilyParseDonorUpdates(fileStream).ReadLazyDonorUpdates();
        lazyParsedDonors.Invoking(lazyDonors => lazyDonors.ToList()).Should().Throw<MalformedDonorFileException>();
    }

    [Test]
    public void ImportDonorFile_DiffModeWithNonAdditions_DoesNotThrow()
    {
        var variedDonors =
            DonorUpdateBuilder.New
                .WithSequence(donor => donor.ChangeType, EnumExtensions.EnumerateValues<ImportDonorChangeType>())
                .Build(10);
        var fileStream = DonorImportFileContentsBuilder.New
            .With(file => file.updateMode, UpdateMode.Differential)
            .WithDonors(variedDonors.ToArray())
            .Build().ToStream();
        var lazyParsedDonors = donorImportFileParser.PrepareToLazilyParseDonorUpdates(fileStream).ReadLazyDonorUpdates();

        lazyParsedDonors.Invoking(lazyDonors => lazyDonors.ToList()).Should().NotThrow();
    }

    [Test]
    public void ImportDonorFile_WithChangeTypeDelete_WithNullHla_DoesNotThrowException()
    {
        var donor = DonorUpdateBuilder.New.WithHla(null).With(x => x.ChangeType, ImportDonorChangeType.Delete).Build();
        var donorImportFileStream = DonorImportFileContentsBuilder.New.WithDonors(donor).Build().ToStream();

        var lazyParsedDonors = donorImportFileParser.PrepareToLazilyParseDonorUpdates(donorImportFileStream).ReadLazyDonorUpdates();

        lazyParsedDonors.Invoking(donors => donors.ToList()).Should().NotThrow();
    }

    [Test]
    public void ImportDonorFile_WithChangeTypeNotDelete_WithNullHla_ThrowsMalformedDonorFileException()
    {
        var donor = DonorUpdateBuilder.New.WithHla(null).With(x => x.ChangeType, ImportDonorChangeType.Upsert).Build();
        var donorImportFileStream = DonorImportFileContentsBuilder.New.WithDonors(donor).Build().ToStream();

        var lazyParsedDonors = donorImportFileParser.PrepareToLazilyParseDonorUpdates(donorImportFileStream).ReadLazyDonorUpdates();

        lazyParsedDonors.Invoking(donors => donors.ToList()).Should().Throw<MalformedDonorFileException>();
    }

    [Test]
    public void ReadLazyDonorUpdates_CollectsDistinctRegistryCodesInOrdinalOrder()
    {
        var donors = DonorUpdateBuilder.New
            .WithSequence(donor => donor.RegistryCode, new[] { "B", "A", "B", null, "" })
            .Build(5);
        var fileStream = DonorImportFileContentsBuilder.New.WithDonors(donors.ToArray()).Build().ToStream();
        var lazyFile = donorImportFileParser.PrepareToLazilyParseDonorUpdates(fileStream);

        lazyFile.ReadLazyDonorUpdates().ToList();

        lazyFile.RegistryCodes.Should().Equal("A", "B");
    }
}