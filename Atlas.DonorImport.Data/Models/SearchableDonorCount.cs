using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Atlas.DonorImport.Data.Context;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Atlas.DonorImport.Data.Models;

/// <summary>
/// The last searchable donor count that was sent to Application Insights for one registry and donor type.
/// </summary>
/// <remarks>
/// Kept so that the next run can send 0 for a registry and donor type that have no donors any more: the count query
/// only returns the registries and donor types that still have donors.
/// </remarks>
[Table(TableName)]
public class SearchableDonorCount
{
    internal const string TableName = "SearchableDonorCounts";
    internal static readonly string QualifiedTableName = $"{DonorContext.Schema}.{TableName}";

    [MaxLength(256)]
    public string RegistryCode { get; set; }

    public DatabaseDonorType DonorType { get; set; }

    public long DonorCount { get; set; }

    public DateTimeOffset RecordedAt { get; set; }
}

internal static class SearchableDonorCountModelBuilder
{
    public static void SetUpModel(this EntityTypeBuilder<SearchableDonorCount> model)
    {
        model.HasKey(c => new { c.RegistryCode, c.DonorType });
    }
}
