using Microsoft.Extensions.Configuration;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;

/// <summary>
/// The settings of the tests: appsettings.json, then environment variables (e.g. <c>InProcessTests__SqlServerConnection</c>).
/// </summary>
internal static class TestSettings
{
    /// <summary>Without it the tests ignore themselves: they need the containers. See README.md.</summary>
    public const string RunVariable = "RUN_DATA_REFRESH_IN_PROCESS_TESTS";

    /// <summary>
    /// The category of the tests that need the containers. The Atlas build runs the other tests of this project, with
    /// the unit tests, by leaving this category out.
    /// </summary>
    public const string InProcessCategory = "InProcess";

    private const string Placeholder = "override-this";

    public static IConfiguration Configuration { get; } = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json")
        .AddEnvironmentVariables()
        .Build();

    public static InProcessTestSettings Tests { get; } = Configuration.GetSection("InProcessTests").Get<InProcessTestSettings>();

    /// <summary>Settings of the Data Refresh function app, on top of its local.settings.template.json.</summary>
    public static IReadOnlyDictionary<string, string> DataRefreshFunctions => Section("DataRefreshFunctions");

    /// <summary>Settings of the precompute worker, on top of its appsettings.json.</summary>
    public static IReadOnlyDictionary<string, string> PrecomputeWorker => Section("PrecomputeWorker");

    public static bool ShouldRun => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RunVariable));

    public static void AssertConfigured()
    {
        if (string.IsNullOrWhiteSpace(Tests.SqlServerConnection) || Tests.SqlServerConnection == Placeholder)
        {
            throw new InvalidOperationException(
                "Set InProcessTests__SqlServerConnection to the SQL Server of the tests, e.g. " +
                "\"Data Source=localhost,1433;User ID=sa;Password=<password>;TrustServerCertificate=True;\".");
        }
    }

    /// <summary>
    /// The keys of a section as the apps read them. A key with a colon in its name (e.g. "DataRefresh:CronTab") is
    /// a nested path in configuration, so the section is flattened back to it.
    /// </summary>
    private static IReadOnlyDictionary<string, string> Section(string name)
    {
        var section = Configuration.GetSection(name);
        return section.AsEnumerable(makePathsRelative: true)
            .Where(pair => pair.Value != null)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }
}

internal class InProcessTestSettings
{
    public string SqlServerConnection { get; set; }
    public string DatabaseNamePrefix { get; set; }

    /// <summary>Leaves the databases of the last test in place, to look into them. They are dropped when the next test starts.</summary>
    public bool KeepDatabases { get; set; }
    public string AzureStorageConnection { get; set; }
    public string RedisConnection { get; set; }
    public string ServiceBusConnection { get; set; }
    public string ServiceBusAdministrationConnection { get; set; }
    public ServiceBusEntitySettings ServiceBus { get; set; }
    public TimeoutSettings Timeouts { get; set; }
    public SeedSettings Seed { get; set; }
    public FailedBatchesSettings FailedBatches { get; set; }
}

internal class ServiceBusEntitySettings
{
    public int LockDurationSeconds { get; set; }
    public int MessageTimeToLiveMinutes { get; set; }
    public int MaxDeliveryCount { get; set; }
    public int PrecomputationMaxDeliveryCount { get; set; }
}

internal class TimeoutSettings
{
    public int RefreshCompletedMinutes { get; set; }
    public int PollIntervalMilliseconds { get; set; }
    public int HostStopSeconds { get; set; }

    public TimeSpan RefreshCompleted => TimeSpan.FromMinutes(RefreshCompletedMinutes);
    public TimeSpan PollInterval => TimeSpan.FromMilliseconds(PollIntervalMilliseconds);
    public TimeSpan HostStop => TimeSpan.FromSeconds(HostStopSeconds);
}

internal class SeedSettings
{
    public int DonorCount { get; set; }
}

internal class FailedBatchesSettings
{
    /// <summary>The batches that the broken worker fails, before it is fixed.</summary>
    public int FailedBatchCount { get; set; }
    public int GroupsPerBatch { get; set; }
    public double MaxFailedDonorFraction { get; set; }
}
