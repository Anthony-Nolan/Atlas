using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Atlas.RepeatSearch.Data.Models;
using Atlas.RepeatSearch.Data.Settings;
using Dapper;
using Microsoft.Data.SqlClient;
using MoreLinq;

namespace Atlas.RepeatSearch.Data.Repositories
{
    /// <summary>
    /// The right of one delivery of a results message to store the canonical result set of a search.
    /// </summary>
    /// <param name="SetId">Id of the canonical result set.</param>
    /// <param name="StoreAttemptId">Id of this delivery's attempt: the set must still have it to take chunks and to be completed.</param>
    /// <param name="TookOver">True if the set was already in progress, from an earlier delivery, so its rows were deleted.</param>
    public record CanonicalResultSetStoreClaim(int SetId, Guid StoreAttemptId, bool TookOver);

    public interface ICanonicalResultSetRepository
    {
        /// <summary>
        /// Starts storing the canonical result set of an original search.
        /// Creates the set as <see cref="CanonicalResultSetStatus.InProgress"/>, or takes over a set that is still in progress from an
        /// earlier delivery and deletes its rows.
        /// </summary>
        /// <returns>
        /// The claim to add chunks with, or null if the set is already complete, or the retention job is deleting it
        /// (<see cref="CanonicalResultSetStatus.Deleting"/>) or has expired it (<see cref="CanonicalResultSetStatus.Expired"/>).
        /// </returns>
        Task<CanonicalResultSetStoreClaim> StartStoringResultSet(string searchRequestId);

        /// <summary>
        /// Inserts one chunk of donor codes, committed on its own.
        /// Throws <see cref="CanonicalResultSetClaimLostException"/> if another delivery has taken over the set.
        /// </summary>
        Task AddResultsChunk(CanonicalResultSetStoreClaim claim, IReadOnlyCollection<string> externalDonorCodes);

        /// <summary>
        /// Marks the set as <see cref="CanonicalResultSetStatus.Complete"/>.
        /// Throws <see cref="CanonicalResultSetClaimLostException"/> if another delivery has taken over the set.
        /// </summary>
        Task CompleteResultSet(CanonicalResultSetStoreClaim claim);

        /// <returns>
        /// A <see cref="CanonicalResultSet"/> with no search results populated.
        /// </returns>
        Task<CanonicalResultSet> GetCanonicalResultSetSummary(string searchRequestId);

        Task<ICollection<SearchResult>> GetCanonicalResults(string searchRequestId);

        /// <summary>
        /// In one transaction: adds and removes donor codes in the canonical result set of the original search, and writes the history record
        /// of the repeat search. If the repeat search already has a history record, nothing is changed, so a repeat search changes the set once.
        /// The transactions of repeat searches of the same original search run one after the other, and a donor code that is already in the set
        /// is not added again.
        /// </summary>
        /// <returns>False if the repeat search already had a history record, so nothing was changed.</returns>
        Task<bool> ApplyDiffAndRecordRepeatSearch(
            RepeatSearchHistoryRecord historyRecord,
            IReadOnlyCollection<string> donorCodesToAdd,
            IReadOnlyCollection<string> donorCodesToRemove);

        /// <summary>
        /// Sets <see cref="CanonicalResultSet.LastUsedAt"/> of the set to now, if the set is <see cref="CanonicalResultSetStatus.Complete"/>.
        /// A repeat search calls this before it reads the set. The check and the update are one statement, so the retention job cannot start
        /// to delete the set after the check (see <see cref="StartDeletingExpiredResultSet"/>).
        /// </summary>
        /// <returns>
        /// True if the set is complete and is now marked as used; false if it is not stored, in progress, being deleted, or expired.
        /// </returns>
        Task<bool> MarkResultSetUsed(string searchRequestId);

        /// <summary>
        /// Marks the set with the oldest <see cref="CanonicalResultSet.LastUsedAt"/> before <paramref name="cutOff"/> as
        /// <see cref="CanonicalResultSetStatus.Deleting"/>, in any status except <see cref="CanonicalResultSetStatus.Expired"/>.
        /// The check of the date and the update are one statement, so a repeat search that marks the set as used first keeps it. A set that
        /// an earlier run left in <see cref="CanonicalResultSetStatus.Deleting"/> keeps its date, so it is still the oldest set, and it is
        /// continued first. This needs the same or a shorter retention: a longer retention gives an earlier cut-off, and the set is taken
        /// again only when its date is before that cut-off.
        /// </summary>
        /// <returns>The id of the set, or null if no set was last used before the cut-off.</returns>
        Task<int?> StartDeletingExpiredResultSet(DateTimeOffset cutOff, CancellationToken cancellationToken);

        /// <summary>
        /// Deletes up to <paramref name="batchSize"/> donor codes of a set, in a transaction of its own.
        /// </summary>
        /// <returns>The number of deleted rows. For a set that is being deleted, fewer than the batch size means that no row is left.</returns>
        Task<int> DeleteResultsBatch(int setId, int batchSize, CancellationToken cancellationToken);

        /// <summary>
        /// Marks a set that is <see cref="CanonicalResultSetStatus.Deleting"/> as <see cref="CanonicalResultSetStatus.Expired"/>, after all of
        /// its donor codes are deleted. The row stays as a marker.
        /// </summary>
        Task MarkResultSetExpired(int setId, CancellationToken cancellationToken);
    }

    public class CanonicalResultSetRepository : ICanonicalResultSetRepository
    {
        private const int DeleteBatchSize = 10000;

        // The maximum number of donor codes in one statement of the transaction that applies the diff of a repeat search:
        // - Dapper sends each donor code as one parameter, and SQL Server takes at most 2100 parameters in one command.
        // - When one statement gets 5,000 locks on one index, SQL Server can change them into one lock on the whole table. The transaction
        //   then holds that lock until it commits, so all other writes to SearchResults wait.
        private const int DiffBatchSize = 2000;

        private readonly string connectionString;
        private readonly int sqlBulkCopyBatchSize;
        private readonly int sqlBulkCopyBatchTimeout;

        public CanonicalResultSetRepository(ConnectionStrings connectionStrings, StoreOriginalSearchResultsBulkCopySettings settings)
        {
            connectionString = connectionStrings.RepeatSearchSqlConnectionString;
            sqlBulkCopyBatchSize = settings.BatchSize;
            sqlBulkCopyBatchTimeout = settings.Timeout;
        }

        public async Task<CanonicalResultSetStoreClaim> StartStoringResultSet(string searchRequestId)
        {
            var storeAttemptId = Guid.NewGuid();

            // The insert is tried first, without a check: the set rarely exists, and a check before the insert would need range locks
            // (updlock, serializable) to be safe. On a duplicate key, the set is taken over if it is still in progress.
            var sql = @$"
                BEGIN TRY
                    INSERT INTO {CanonicalResultSet.QualifiedTableName}
                    ({nameof(CanonicalResultSet.OriginalSearchRequestId)}, {nameof(CanonicalResultSet.Status)}, {nameof(CanonicalResultSet.StoreAttemptId)},
                     {nameof(CanonicalResultSet.LastUsedAt)})
                    VALUES (@{nameof(searchRequestId)}, @InProgress, @{nameof(storeAttemptId)}, SYSDATETIMEOFFSET());

                    SELECT CAST(SCOPE_IDENTITY() AS int) AS SetId, CAST(0 AS bit) AS TookOver;
                END TRY
                BEGIN CATCH
                    IF ERROR_NUMBER() NOT IN (2601, 2627)
                        THROW;

                    UPDATE {CanonicalResultSet.QualifiedTableName}
                    SET {nameof(CanonicalResultSet.StoreAttemptId)} = @{nameof(storeAttemptId)},
                        {nameof(CanonicalResultSet.LastUsedAt)} = SYSDATETIMEOFFSET()
                    OUTPUT inserted.{nameof(CanonicalResultSet.Id)} AS SetId, CAST(1 AS bit) AS TookOver
                    WHERE {nameof(CanonicalResultSet.OriginalSearchRequestId)} = @{nameof(searchRequestId)}
                    AND {nameof(CanonicalResultSet.Status)} = @InProgress;
                END CATCH";

            StartedSet started;
            await using (var conn = new SqlConnection(connectionString))
            {
                started = await conn.QuerySingleOrDefaultAsync<StartedSet>(sql, new
                {
                    searchRequestId,
                    storeAttemptId,
                    InProgress = (int)CanonicalResultSetStatus.InProgress
                });
            }

            // No row: the set exists, and it is complete, or the retention job is deleting it or has expired it.
            if (started == null)
            {
                return null;
            }

            if (started.TookOver)
            {
                await DeleteAllResultsFromSet(started.SetId);
            }

            return new CanonicalResultSetStoreClaim(started.SetId, storeAttemptId, started.TookOver);
        }

        public async Task AddResultsChunk(CanonicalResultSetStoreClaim claim, IReadOnlyCollection<string> externalDonorCodes)
        {
            // Not atomic with the insert: see CanonicalResultSet.StoreAttemptId for why the unique index of SearchResults keeps the set correct.
            await ThrowIfClaimLost(claim);

            if (externalDonorCodes.Count == 0)
            {
                return;
            }

            await AddResultsToSet(externalDonorCodes, claim.SetId, SqlBulkCopyOptions.UseInternalTransaction);
        }

        public async Task CompleteResultSet(CanonicalResultSetStoreClaim claim)
        {
            var sql = @$"
                UPDATE {CanonicalResultSet.QualifiedTableName}
                SET {nameof(CanonicalResultSet.Status)} = @Complete
                WHERE {nameof(CanonicalResultSet.Id)} = @{nameof(claim.SetId)}
                AND {nameof(CanonicalResultSet.StoreAttemptId)} = @{nameof(claim.StoreAttemptId)}
                AND {nameof(CanonicalResultSet.Status)} = @InProgress";

            int updatedRows;
            await using (var conn = new SqlConnection(connectionString))
            {
                updatedRows = await conn.ExecuteAsync(sql, new
                {
                    claim.SetId,
                    claim.StoreAttemptId,
                    InProgress = (int)CanonicalResultSetStatus.InProgress,
                    Complete = (int)CanonicalResultSetStatus.Complete
                });
            }

            if (updatedRows == 0)
            {
                throw new CanonicalResultSetClaimLostException(claim);
            }
        }

        public async Task<CanonicalResultSet> GetCanonicalResultSetSummary(string searchRequestId)
        {
            var sql = @$"
                SELECT * FROM {CanonicalResultSet.QualifiedTableName}
                WHERE {nameof(CanonicalResultSet.OriginalSearchRequestId)} = @{nameof(searchRequestId)}";

            await using (var conn = new SqlConnection(connectionString))
            {
                return await conn.QuerySingleOrDefaultAsync<CanonicalResultSet>(sql, new {searchRequestId});
            }
        }

        public async Task<ICollection<SearchResult>> GetCanonicalResults(string searchRequestId)
        {
            var sql = @$"
                SELECT * FROM {SearchResult.QualifiedTableName} sr
                JOIN {CanonicalResultSet.QualifiedTableName} crs on crs.{nameof(CanonicalResultSet.Id)} = sr.{nameof(SearchResult.CanonicalResultSetId)}
                WHERE crs.{nameof(CanonicalResultSet.OriginalSearchRequestId)} = @{nameof(searchRequestId)}";

            await using (var conn = new SqlConnection(connectionString))
            {
                return (await conn.QueryAsync<SearchResult>(sql, new {searchRequestId})).ToList();
            }
        }

        public async Task<bool> ApplyDiffAndRecordRepeatSearch(
            RepeatSearchHistoryRecord historyRecord,
            IReadOnlyCollection<string> donorCodesToAdd,
            IReadOnlyCollection<string> donorCodesToRemove)
        {
            // UPDLOCK and HOLDLOCK keep the key range of this repeat search id locked until the end of the transaction: another delivery of the
            // same repeat search waits here, and then finds the record of this one.
            var recordCountSql = @$"
                SELECT COUNT(*) FROM {RepeatSearchHistoryRecord.QualifiedTableName} WITH (UPDLOCK, HOLDLOCK)
                WHERE {nameof(RepeatSearchHistoryRecord.RepeatSearchRequestId)} = @{nameof(RepeatSearchHistoryRecord.RepeatSearchRequestId)}";

            // UPDLOCK keeps the row of the set locked until the end of the transaction, so the diffs of two repeat searches of the same original
            // search are applied one after the other. The second one then reads the donor codes that the first one added.
            var setIdSql = @$"
                SELECT {nameof(CanonicalResultSet.Id)} FROM {CanonicalResultSet.QualifiedTableName} WITH (UPDLOCK)
                WHERE {nameof(CanonicalResultSet.OriginalSearchRequestId)} = @{nameof(RepeatSearchHistoryRecord.OriginalSearchRequestId)}";

            var storedCodesSql = @$"
                SELECT {nameof(SearchResult.ExternalDonorCode)} FROM {SearchResult.QualifiedTableName}
                WHERE {nameof(SearchResult.CanonicalResultSetId)} = @setId
                AND {nameof(SearchResult.ExternalDonorCode)} IN @donorCodes";

            var removeSql = @$"
                DELETE FROM {SearchResult.QualifiedTableName}
                WHERE {nameof(SearchResult.CanonicalResultSetId)} = @setId
                AND {nameof(SearchResult.ExternalDonorCode)} IN @donorCodes";

            var insertHistorySql = @$"
                INSERT INTO {RepeatSearchHistoryRecord.QualifiedTableName}
                ({nameof(RepeatSearchHistoryRecord.OriginalSearchRequestId)}, {nameof(RepeatSearchHistoryRecord.RepeatSearchRequestId)},
                {nameof(RepeatSearchHistoryRecord.SearchCutoffDate)}, {nameof(RepeatSearchHistoryRecord.DateCreated)},
                {nameof(RepeatSearchHistoryRecord.AddedResultCount)}, {nameof(RepeatSearchHistoryRecord.UpdatedResultCount)},
                {nameof(RepeatSearchHistoryRecord.RemovedResultCount)})
                VALUES
                (@{nameof(RepeatSearchHistoryRecord.OriginalSearchRequestId)}, @{nameof(RepeatSearchHistoryRecord.RepeatSearchRequestId)},
                @{nameof(RepeatSearchHistoryRecord.SearchCutoffDate)}, @{nameof(RepeatSearchHistoryRecord.DateCreated)},
                @{nameof(RepeatSearchHistoryRecord.AddedResultCount)}, @{nameof(RepeatSearchHistoryRecord.UpdatedResultCount)},
                @{nameof(RepeatSearchHistoryRecord.RemovedResultCount)})";

            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync();
            // A transaction that is not committed is rolled back when it is disposed.
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();

            var recordCount = await connection.ExecuteScalarAsync<int>(
                recordCountSql, new { historyRecord.RepeatSearchRequestId }, transaction);
            if (recordCount > 0)
            {
                return false;
            }

            var setId = await connection.QuerySingleAsync<int>(setIdSql, new { historyRecord.OriginalSearchRequestId }, transaction);

            // Another repeat search of the same original search can add a donor of this diff after this diff was calculated.
            // The unique index of SearchResults does not allow that donor code again.
            var donorCodesNotInSet = new List<string>();
            foreach (var donorCodeBatch in donorCodesToAdd.Batch(DiffBatchSize))
            {
                var donorCodes = donorCodeBatch.ToList();
                var storedDonorCodes = (await connection.QueryAsync<string>(storedCodesSql, new { setId, donorCodes }, transaction)).ToHashSet();
                donorCodesNotInSet.AddRange(donorCodes.Where(code => !storedDonorCodes.Contains(code)));
            }

            if (donorCodesNotInSet.Count > 0)
            {
                using var sqlBulk = BuildResultsBulkCopy(connection, transaction);
                await sqlBulk.WriteToServerAsync(BuildResultsInsertDataTable(setId, donorCodesNotInSet));
            }

            foreach (var donorCodeBatch in donorCodesToRemove.Batch(DiffBatchSize))
            {
                await connection.ExecuteAsync(removeSql, new { setId, donorCodes = donorCodeBatch.ToList() }, transaction);
            }

            await connection.ExecuteAsync(insertHistorySql, historyRecord, transaction);

            await transaction.CommitAsync();
            return true;
        }

        public async Task<bool> MarkResultSetUsed(string searchRequestId)
        {
            var sql = @$"
                UPDATE {CanonicalResultSet.QualifiedTableName}
                SET {nameof(CanonicalResultSet.LastUsedAt)} = SYSDATETIMEOFFSET()
                WHERE {nameof(CanonicalResultSet.OriginalSearchRequestId)} = @{nameof(searchRequestId)}
                AND {nameof(CanonicalResultSet.Status)} = @Complete";

            await using (var conn = new SqlConnection(connectionString))
            {
                var updatedRows = await conn.ExecuteAsync(sql, new {searchRequestId, Complete = (int)CanonicalResultSetStatus.Complete});
                return updatedRows > 0;
            }
        }

        // An UPDATE reads the row that it changes with the latest committed values, also under read committed snapshot, and waits for
        // a concurrent update of that row. So the date check sees the result of a MarkResultSetUsed that runs at the same time.
        // The status check is a literal, not a parameter, so that SQL Server can use the filtered index
        // CanonicalResultSet.LastUsedAtIndexName, which does not include expired sets.
        internal static readonly string StartDeletingExpiredResultSetSql = @$"
                WITH oldestSet AS (
                    SELECT TOP (1) {nameof(CanonicalResultSet.Id)}, {nameof(CanonicalResultSet.Status)}
                    FROM {CanonicalResultSet.QualifiedTableName}
                    WHERE {nameof(CanonicalResultSet.LastUsedAt)} < @cutOff
                    AND {nameof(CanonicalResultSet.Status)} <> {(int)CanonicalResultSetStatus.Expired}
                    ORDER BY {nameof(CanonicalResultSet.LastUsedAt)}, {nameof(CanonicalResultSet.Id)}
                )
                UPDATE oldestSet
                SET {nameof(CanonicalResultSet.Status)} = @Deleting
                OUTPUT inserted.{nameof(CanonicalResultSet.Id)}";

        public async Task<int?> StartDeletingExpiredResultSet(DateTimeOffset cutOff, CancellationToken cancellationToken)
        {
            await using (var conn = new SqlConnection(connectionString))
            {
                return await conn.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
                    StartDeletingExpiredResultSetSql,
                    new {cutOff, Deleting = (int)CanonicalResultSetStatus.Deleting},
                    cancellationToken: cancellationToken));
            }
        }

        public async Task<int> DeleteResultsBatch(int setId, int batchSize, CancellationToken cancellationToken)
        {
            await using (var conn = new SqlConnection(connectionString))
            {
                return await DeleteResultsBatch(conn, setId, batchSize, cancellationToken);
            }
        }

        public async Task MarkResultSetExpired(int setId, CancellationToken cancellationToken)
        {
            var sql = @$"
                UPDATE {CanonicalResultSet.QualifiedTableName}
                SET {nameof(CanonicalResultSet.Status)} = @Expired
                WHERE {nameof(CanonicalResultSet.Id)} = @{nameof(setId)}
                AND {nameof(CanonicalResultSet.Status)} = @Deleting";

            await using (var conn = new SqlConnection(connectionString))
            {
                await conn.ExecuteAsync(new CommandDefinition(
                    sql,
                    new
                    {
                        setId,
                        Deleting = (int)CanonicalResultSetStatus.Deleting,
                        Expired = (int)CanonicalResultSetStatus.Expired
                    },
                    cancellationToken: cancellationToken));
            }
        }

        private async Task AddResultsToSet(IReadOnlyCollection<string> externalDonorCodes, int resultSetId, SqlBulkCopyOptions options)
        {
            var resultEntryDataTable = BuildResultsInsertDataTable(resultSetId, externalDonorCodes);
            using (var sqlBulk = BuildResultsBulkCopy(options))
            {
                await sqlBulk.WriteToServerAsync(resultEntryDataTable);
            }
        }

        private async Task ThrowIfClaimLost(CanonicalResultSetStoreClaim claim)
        {
            var sql = @$"
                SELECT COUNT(*) FROM {CanonicalResultSet.QualifiedTableName}
                WHERE {nameof(CanonicalResultSet.Id)} = @{nameof(claim.SetId)}
                AND {nameof(CanonicalResultSet.StoreAttemptId)} = @{nameof(claim.StoreAttemptId)}
                AND {nameof(CanonicalResultSet.Status)} = @InProgress";

            int claimedSets;
            await using (var conn = new SqlConnection(connectionString))
            {
                claimedSets = await conn.ExecuteScalarAsync<int>(sql, new
                {
                    claim.SetId,
                    claim.StoreAttemptId,
                    InProgress = (int)CanonicalResultSetStatus.InProgress
                });
            }

            if (claimedSets == 0)
            {
                throw new CanonicalResultSetClaimLostException(claim);
            }
        }

        /// <summary>
        /// Deletes in batches, so that a large set does not fill the transaction log in one statement.
        /// </summary>
        private async Task DeleteAllResultsFromSet(int resultSetId)
        {
            await using (var conn = new SqlConnection(connectionString))
            {
                int deletedRows;
                do
                {
                    deletedRows = await DeleteResultsBatch(conn, resultSetId, DeleteBatchSize, CancellationToken.None);
                } while (deletedRows == DeleteBatchSize);
            }
        }

        private async Task<int> DeleteResultsBatch(SqlConnection conn, int resultSetId, int batchSize, CancellationToken cancellationToken)
        {
            var sql = @$"
                DELETE TOP (@{nameof(batchSize)}) FROM {SearchResult.QualifiedTableName}
                WHERE {nameof(SearchResult.CanonicalResultSetId)} = @{nameof(resultSetId)}";

            return await conn.ExecuteAsync(new CommandDefinition(
                sql,
                new {resultSetId, batchSize},
                commandTimeout: sqlBulkCopyBatchTimeout,
                cancellationToken: cancellationToken));
        }

        private SqlBulkCopy BuildResultsBulkCopy(SqlBulkCopyOptions options) =>
            ConfigureResultsBulkCopy(new SqlBulkCopy(connectionString, options));

        private SqlBulkCopy BuildResultsBulkCopy(SqlConnection connection, SqlTransaction transaction)
        {
            var sqlBulk = ConfigureResultsBulkCopy(new SqlBulkCopy(connection, SqlBulkCopyOptions.Default, transaction));
            // Each batch is sent as one statement.
            sqlBulk.BatchSize = DiffBatchSize;
            return sqlBulk;
        }

        private SqlBulkCopy ConfigureResultsBulkCopy(SqlBulkCopy sqlBulk)
        {
            sqlBulk.BatchSize = sqlBulkCopyBatchSize;
            sqlBulk.DestinationTableName = SearchResult.QualifiedTableName;
            sqlBulk.BulkCopyTimeout = sqlBulkCopyBatchTimeout;
            sqlBulk.ColumnMappings.Add(nameof(SearchResult.Id), nameof(SearchResult.Id));
            sqlBulk.ColumnMappings.Add(nameof(SearchResult.ExternalDonorCode), nameof(SearchResult.ExternalDonorCode));
            sqlBulk.ColumnMappings.Add(nameof(SearchResult.CanonicalResultSetId), nameof(SearchResult.CanonicalResultSetId));
            return sqlBulk;
        }

        private DataTable BuildResultsInsertDataTable(int canonicalResultSetId, IEnumerable<string> externalDonorCodes)
        {
            var dataTable = new DataTable();
            dataTable.Columns.Add(nameof(SearchResult.Id));
            dataTable.Columns.Add(nameof(SearchResult.ExternalDonorCode));
            dataTable.Columns.Add(nameof(SearchResult.CanonicalResultSetId));

            foreach (var donorId in externalDonorCodes)
            {
                dataTable.Rows.Add(0, donorId, canonicalResultSetId);
            }

            return dataTable;
        }

        private class StartedSet
        {
            public int SetId { get; set; }
            public bool TookOver { get; set; }
        }
    }

    public class CanonicalResultSetClaimLostException : Exception
    {
        public CanonicalResultSetClaimLostException(CanonicalResultSetStoreClaim claim)
            : base($"Another delivery has taken over or completed canonical result set {claim.SetId}, so store attempt {claim.StoreAttemptId} stops.")
        {
        }
    }
}
