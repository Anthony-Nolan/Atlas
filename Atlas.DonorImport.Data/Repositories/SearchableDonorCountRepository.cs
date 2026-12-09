using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Atlas.DonorImport.Data.Models;
using Dapper;

namespace Atlas.DonorImport.Data.Repositories;

/// <summary>
/// The last searchable donor counts that were sent to Application Insights.
/// </summary>
public interface ISearchableDonorCountRepository
{
    Task<IReadOnlyCollection<SearchableDonorCount>> GetLastRecordedCounts();

    /// <summary>
    /// Replaces all the stored counts with <paramref name="counts"/>, in one transaction.
    /// </summary>
    Task ReplaceRecordedCounts(IReadOnlyCollection<SearchableDonorCount> counts);
}

public class SearchableDonorCountRepository : DonorRepositoryBase, ISearchableDonorCountRepository
{
    public SearchableDonorCountRepository(string connectionString) : base(connectionString)
    {
    }

    public async Task<IReadOnlyCollection<SearchableDonorCount>> GetLastRecordedCounts()
    {
        var sql = @$"
                    SELECT
                        {nameof(SearchableDonorCount.RegistryCode)},
                        {nameof(SearchableDonorCount.DonorType)},
                        {nameof(SearchableDonorCount.DonorCount)},
                        {nameof(SearchableDonorCount.RecordedAt)}
                    FROM {SearchableDonorCount.QualifiedTableName}
                    ";
        await using var connection = NewConnection();
        return (await connection.QueryAsync<SearchableDonorCount>(sql)).ToList();
    }

    public async Task ReplaceRecordedCounts(IReadOnlyCollection<SearchableDonorCount> counts)
    {
        var deleteSql = $"DELETE FROM {SearchableDonorCount.QualifiedTableName}";
        var insertSql = @$"
                    INSERT INTO {SearchableDonorCount.QualifiedTableName}
                        ({nameof(SearchableDonorCount.RegistryCode)}, {nameof(SearchableDonorCount.DonorType)},
                         {nameof(SearchableDonorCount.DonorCount)}, {nameof(SearchableDonorCount.RecordedAt)})
                    VALUES
                        (@{nameof(SearchableDonorCount.RegistryCode)}, @{nameof(SearchableDonorCount.DonorType)},
                         @{nameof(SearchableDonorCount.DonorCount)}, @{nameof(SearchableDonorCount.RecordedAt)})
                    ";

        // One row for each registry and donor type: a few hundred rows at most.
        await using var connection = NewConnection();
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync(deleteSql, transaction: transaction);
        await connection.ExecuteAsync(insertSql, counts, transaction);
        await transaction.CommitAsync();
    }
}
