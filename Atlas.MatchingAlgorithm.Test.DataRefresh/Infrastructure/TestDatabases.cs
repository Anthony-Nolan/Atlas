using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using DonorContextFactory = Atlas.DonorImport.Data.Context.ContextFactory;
using MatchPredictionContextFactory = Atlas.MatchPrediction.Data.Context.ContextFactory;
using PersistentContextFactory = Atlas.MatchingAlgorithm.Data.Persistent.Context.ContextFactory;
using TransientContextFactory = Atlas.MatchingAlgorithm.Data.Context.ContextFactory;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;

/// <summary>
/// The five databases of a data refresh, created and migrated for one test, and dropped after it: the persistent
/// database, the transient databases A and B, the donor store and the match prediction database. The connection strings
/// are those the apps read, under the names they read them by.
/// </summary>
internal sealed class TestDatabases
{
    private readonly string serverConnection;
    private readonly string namePrefix;

    public TestDatabases(string serverConnection, string namePrefix)
    {
        this.serverConnection = serverConnection;
        this.namePrefix = namePrefix;
    }

    public string Persistent => ConnectionString("Persistent");
    public string TransientA => ConnectionString("A");
    public string TransientB => ConnectionString("B");
    public string Donor => ConnectionString("Donor");
    public string MatchPrediction => ConnectionString("MatchPrediction");

    /// <summary>As the apps read them: ConnectionStrings:&lt;name&gt;.</summary>
    public IReadOnlyDictionary<string, string> AppConnectionStrings => new Dictionary<string, string>
    {
        ["ConnectionStrings:PersistentSql"] = Persistent,
        ["ConnectionStrings:SqlA"] = TransientA,
        ["ConnectionStrings:SqlB"] = TransientB,
        ["ConnectionStrings:DonorSql"] = Donor,
        ["ConnectionStrings:MatchPredictionSql"] = MatchPrediction,
    };

    /// <summary>Drops what an earlier run may have left, then creates and migrates each database.</summary>
    public async Task Recreate()
    {
        await Drop();

        await new PersistentContextFactory().Create(Persistent).Database.MigrateAsync();
        await new TransientContextFactory().Create(TransientA).Database.MigrateAsync();
        await new TransientContextFactory().Create(TransientB).Database.MigrateAsync();
        await new DonorContextFactory().Create(Donor).Database.MigrateAsync();
        await new MatchPredictionContextFactory().Create(MatchPrediction).Database.MigrateAsync();
    }

    public async Task Drop()
    {
        // The hosts of the test are stopped by now, but pooled connections stay open, and a database in use cannot be dropped.
        SqlConnection.ClearAllPools();

        await using var connection = new SqlConnection(serverConnection);
        await connection.OpenAsync();

        foreach (var name in new[] { "Persistent", "A", "B", "Donor", "MatchPrediction" }.Select(DatabaseName))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{name}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{name}];
                END
                """;
            await command.ExecuteNonQueryAsync();
        }
    }

    private string DatabaseName(string suffix) => $"{namePrefix}{suffix}";

    private string ConnectionString(string suffix) => new SqlConnectionStringBuilder(serverConnection)
    {
        InitialCatalog = DatabaseName(suffix),
        MultipleActiveResultSets = true,
    }.ConnectionString;
}
