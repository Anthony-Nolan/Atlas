using Atlas.Client.Models.SupportMessages;
using Atlas.MatchingAlgorithm.Client.Models.DataRefresh;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;
using AwesomeAssertions;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json;
using NUnit.Framework;
using StackExchange.Redis;
using PersistentContextFactory = Atlas.MatchingAlgorithm.Data.Persistent.Context.ContextFactory;
using TransientContextFactory = Atlas.MatchingAlgorithm.Data.Context.ContextFactory;
using StoreContextFactory = Atlas.DonorImport.Data.Context.ContextFactory;
using StoreDonor = Atlas.DonorImport.Data.Models.Donor;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;

/// <summary>
/// Everything one test needs, set up for it alone: the five databases, the topics, an empty Redis, the seeded donors
/// and frequency set, and the settings of the two apps. The test starts the hosts it needs, with its own settings on
/// top, and can stop and start them again, as support would restart the apps.
/// </summary>
internal sealed class DataRefreshTestEnvironment : IAsyncDisposable
{
    private readonly InProcessTestSettings settings = TestSettings.Tests;
    private readonly TestDatabases databases;
    private readonly TestServiceBus serviceBus;
    private readonly string outputFolder;
    private readonly List<IAsyncDisposable> hosts = [];
    private readonly DateTime created = DateTime.UtcNow;
    private ServiceBusClient testClient;

    private DataRefreshTestEnvironment(string id)
    {
        databases = new TestDatabases(settings.SqlServerConnection, settings.DatabaseNamePrefix);
        serviceBus = new TestServiceBus(settings.ServiceBusAdministrationConnection, settings.ServiceBus, id);
        outputFolder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "InProcessTests", id);
    }

    public TestDatabases Databases => databases;
    public TimeoutSettings Timeouts => settings.Timeouts;
    public int DonorCount { get; private set; }

    /// <summary>
    /// The keys in Redis once the test data is seeded, before any host starts: the import of the frequency set already
    /// caches the active sets. Only keys beyond these show that the apps used the cache.
    /// </summary>
    public long RedisKeysAfterSeed { get; private set; }

    public static async Task<DataRefreshTestEnvironment> Create(bool distributedCache)
    {
        TestSettings.AssertConfigured();

        var environment = new DataRefreshTestEnvironment(Guid.NewGuid().ToString("N")[..8]) { DistributedCache = distributedCache };
        try
        {
            await environment.SetUp();
        }
        catch (Exception setUpFailure)
        {
            // The test gets no environment to dispose: remove what was set up so far. The set-up failure is the one to
            // report; a failure to remove comes with it.
            try
            {
                await environment.DisposeAsync();
            }
            catch (Exception tearDownFailure)
            {
                throw new AggregateException("The test environment could not be set up, nor removed.", setUpFailure, tearDownFailure);
            }

            throw;
        }

        return environment;
    }

    /// <summary>Whether the apps use Redis, unless a test says otherwise for an app.</summary>
    public bool DistributedCache { get; private init; }

    /// <summary>
    /// The settings of the Data Refresh app: the test settings of appsettings.json, then the containers of this test.
    /// </summary>
    public Dictionary<string, string> DataRefreshSettings(bool? distributedCache = null)
    {
        return Merge(
            TestSettings.DataRefreshFunctions,
            databases.AppConnectionStrings,
            serviceBus.DataRefreshSettings(settings.ServiceBusConnection),
            CommonSettings(distributedCache ?? DistributedCache));
    }

    /// <summary>The settings of the precompute worker, as <see cref="DataRefreshSettings"/>.</summary>
    public Dictionary<string, string> PrecomputeWorkerSettings(bool? distributedCache = null)
    {
        return Merge(
            TestSettings.PrecomputeWorker,
            databases.AppConnectionStrings,
            serviceBus.PrecomputeWorkerSettings(settings.ServiceBusConnection),
            CommonSettings(distributedCache ?? DistributedCache));
    }

    public async Task<DataRefreshFunctionsHost> StartDataRefresh(IReadOnlyDictionary<string, string> appSettings)
    {
        var host = await DataRefreshFunctionsHost.Start(appSettings, TelemetryPath("data-refresh"), Timeouts.HostStop);
        hosts.Add(host);
        return host;
    }

    /// <param name="appSettings">The settings of the worker.</param>
    /// <param name="replaceServices">Replaces services of the worker after its own registrations, e.g. to break it.</param>
    public PrecomputeWorkerHost StartPrecomputeWorker(
        IReadOnlyDictionary<string, string> appSettings,
        Action<IServiceCollection> replaceServices = null)
    {
        var host = PrecomputeWorkerHost.Start(appSettings, TelemetryPath("precompute-worker"), replaceServices);
        hosts.Add(host);
        return host;
    }

    /// <summary>Stops a host, as a restart or a new revision would.</summary>
    public async Task Stop(IAsyncDisposable host)
    {
        hosts.Remove(host);
        await host.DisposeAsync();
    }

    /// <summary>Requests a full data refresh over HTTP, as support would.</summary>
    /// <returns>The id of the record of the refresh.</returns>
    public static async Task<int> RequestDataRefresh(DataRefreshFunctionsHost host)
    {
        var response = await host.Adapter.InvokeHttp(
            "SubmitDataRefreshRequestManual",
            JsonConvert.SerializeObject(new DataRefreshRequest { ForceDataRefresh = true }));

        response.StatusCode.Should().Be(200, response.Body);
        var submitted = JsonConvert.DeserializeObject<DataRefreshResponse>(response.Body);
        submitted.WasRefreshRun.Should().BeTrue();
        return submitted.DataRefreshRecordId!.Value;
    }

    public async Task<DataRefreshRecord> ReadRecord(int recordId)
    {
        await using var context = new PersistentContextFactory().Create(databases.Persistent);
        return await context.DataRefreshRecords.AsNoTracking().SingleAsync(record => record.Id == recordId);
    }

    public Task<DataRefreshRecord> WaitForRecord(
        DataRefreshFunctionsHost host,
        int recordId,
        Func<DataRefreshRecord, bool> isDone,
        TimeSpan timeout,
        string description) =>
        WaitUntil(host, () => ReadRecord(recordId), isDone, timeout, description);

    public Task<T> WaitForTransient<T>(
        DataRefreshFunctionsHost host,
        TransientDatabase database,
        Func<Data.Context.SearchAlgorithmContext, Task<T>> read,
        Func<T, bool> isDone,
        TimeSpan timeout,
        string description) =>
        WaitUntil(host, () => ReadTransient(database, read), isDone, timeout, description);

    /// <summary>
    /// Waits for the message of the record on the completion topic: the app sends it last, after the record is closed
    /// and support has its notification, so everything that the refresh reports has been sent by then. Fails fast as
    /// <see cref="WaitUntil{T}"/>.
    /// </summary>
    public async Task<CompletedDataRefresh> WaitForCompletion(DataRefreshFunctionsHost host, int recordId)
    {
        var received = new List<CompletedDataRefresh>();
        await WaitUntil(
            host,
            async () =>
            {
                received.AddRange(await Receive<CompletedDataRefresh>(serviceBus.CompletedDataRefreshJobsTopic));
                return received;
            },
            messages => messages.Any(message => message.DataRefreshRecordId == recordId),
            Timeouts.RefreshCompleted,
            "the refresh sent its completion message");

        return received.Single(message => message.DataRefreshRecordId == recordId);
    }

    public async Task<T> ReadTransient<T>(TransientDatabase database, Func<Data.Context.SearchAlgorithmContext, Task<T>> read)
    {
        var connection = database == TransientDatabase.DatabaseA ? databases.TransientA : databases.TransientB;
        await using var context = new TransientContextFactory().Create(connection);
        return await read(context);
    }

    public async Task<StoreDonor> ReadStoreDonor(string externalDonorCode)
    {
        await using var context = new StoreContextFactory().Create(databases.Donor);
        return await context.Donors.SingleAsync(donor => donor.ExternalDonorCode == externalDonorCode);
    }

    /// <summary>Adds <see cref="TestData.ExampleDonors"/> to the donor store.</summary>
    public async Task SeedExampleDonors()
    {
        await TestData.SeedExampleDonors(databases.Donor);
        DonorCount += TestData.ExampleDonors.Count;
    }

    /// <summary>The alerts the apps have sent so far, from the test's subscription of the alerts topic.</summary>
    public Task<IReadOnlyList<Alert>> ReceiveAlerts() => Receive<Alert>(serviceBus.AlertsTopic);

    public Task<IReadOnlyList<Notification>> ReceiveNotifications() => Receive<Notification>(serviceBus.NotificationsTopic);

    /// <summary>The number of keys in Redis: shows whether the apps used the distributed cache.</summary>
    public async Task<long> CountRedisKeys()
    {
        await using var redis = await ConnectToRedis();
        long count = 0;
        foreach (var server in redis.GetServers())
        {
            count += await server.DatabaseSizeAsync();
        }

        return count;
    }

    /// <summary>
    /// Stops the hosts, then removes the topics and the databases, also when a step before fails. Attaches the logs of
    /// the hosts to the test result.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        // For the go / no-go: the memory the hosts of the test needed, and how long the test took.
        using (var process = System.Diagnostics.Process.GetCurrentProcess())
        {
            TestContext.Progress.WriteLine(
                $"{TestContext.CurrentContext.Test.Name}: {(DateTime.UtcNow - created).TotalMinutes:F1} min from set-up to tear-down, " +
                $"peak working set of the test process {process.PeakWorkingSet64 / (1024 * 1024)} MB.");
        }

        var failures = new List<Exception>();
        foreach (var host in Enumerable.Reverse(hosts).ToList())
        {
            await Try(() => host.DisposeAsync().AsTask());
        }

        hosts.Clear();

        if (testClient != null)
        {
            await Try(() => testClient.DisposeAsync().AsTask());
        }

        foreach (var file in Directory.Exists(outputFolder) ? Directory.GetFiles(outputFolder) : [])
        {
            TestContext.AddTestAttachment(file);
        }

        await Try(serviceBus.Delete);
        if (!settings.KeepDatabases)
        {
            await Try(databases.Drop);
        }

        if (failures.Count != 0)
        {
            throw new AggregateException("The test environment was not removed in full.", failures);
        }

        return;

        async Task Try(Func<Task> step)
        {
            try
            {
                await step();
            }
            catch (Exception exception)
            {
                failures.Add(exception);
            }
        }
    }

    /// <summary>
    /// Reads until <paramref name="isDone"/> holds. Fails at once when a function of the Data Refresh app has thrown,
    /// and when the timeout runs out, with what it read last.
    /// </summary>
    private async Task<T> WaitUntil<T>(
        DataRefreshFunctionsHost host,
        Func<Task<T>> read,
        Func<T, bool> isDone,
        TimeSpan timeout,
        string description)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (!host.Adapter.Failures.IsEmpty)
            {
                Assert.Fail($"A function of the Data Refresh app failed while waiting until {description}:{Environment.NewLine}" +
                            string.Join(Environment.NewLine, host.Adapter.Failures));
            }

            var value = await read();
            if (isDone(value))
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Not {description} within {timeout}. Last read: {JsonConvert.SerializeObject(value)}");
            }

            await Task.Delay(Timeouts.PollInterval);
        }
    }

    private async Task SetUp()
    {
        Directory.CreateDirectory(outputFolder);
        await databases.Recreate();
        await serviceBus.Create();
        await FlushRedis();

        DonorCount = settings.Seed.DonorCount;
        await TestData.SeedDonors(databases.Donor, DonorCount);
        await TestData.SeedFrequencySet(DataRefreshSettings(), TelemetryPath("seed"));
        RedisKeysAfterSeed = await CountRedisKeys();
    }

    /// <summary>
    /// The cache keeps the active frequency sets, and a new database gives their ids to other sets: a test must not read
    /// what an earlier test left.
    /// </summary>
    private async Task FlushRedis()
    {
        await using var redis = await ConnectToRedis();
        foreach (var server in redis.GetServers())
        {
            await server.FlushAllDatabasesAsync();
        }
    }

    private Task<ConnectionMultiplexer> ConnectToRedis()
    {
        var options = ConfigurationOptions.Parse(settings.RedisConnection);
        options.AllowAdmin = true;
        return ConnectionMultiplexer.ConnectAsync(options);
    }

    private Dictionary<string, string> CommonSettings(bool distributedCache) => new()
    {
        ["DistributedCache:Enabled"] = distributedCache.ToString(),
        ["DistributedCache:ConnectionString"] = settings.RedisConnection,
        ["DistributedCache:ManagedIdentityClientId"] = "",
        ["AzureStorage:ConnectionString"] = settings.AzureStorageConnection,
        ["AzureWebJobsStorage"] = settings.AzureStorageConnection,
        ["HlaMetadataDictionary:AzureStorageConnectionString"] = settings.AzureStorageConnection,
        ["MacDictionary:AzureStorageConnectionString"] = settings.AzureStorageConnection,
        ["ApplicationInsights:ConnectionString"] = TelemetryFileChannel.ConnectionString,
    };

    /// <summary>The messages on the test's subscription of a topic, until it has none for a poll interval.</summary>
    private async Task<IReadOnlyList<T>> Receive<T>(string topic)
    {
        testClient ??= new ServiceBusClient(settings.ServiceBusConnection);
        await using var receiver = testClient.CreateReceiver(topic, TestServiceBus.TestSubscription, new ServiceBusReceiverOptions
        {
            ReceiveMode = ServiceBusReceiveMode.ReceiveAndDelete,
        });

        var messages = new List<T>();
        while (true)
        {
            var batch = await receiver.ReceiveMessagesAsync(maxMessages: 100, maxWaitTime: Timeouts.PollInterval);
            if (batch.Count == 0)
            {
                return messages;
            }

            messages.AddRange(batch.Select(message => JsonConvert.DeserializeObject<T>(message.Body.ToString())));
        }
    }

    private string TelemetryPath(string name) => Path.Combine(outputFolder, $"{name}.log");

    private static Dictionary<string, string> Merge(params IReadOnlyDictionary<string, string>[] layers)
    {
        var merged = new Dictionary<string, string>();
        foreach (var pair in layers.SelectMany(layer => layer))
        {
            merged[pair.Key] = pair.Value;
        }

        return merged;
    }
}
