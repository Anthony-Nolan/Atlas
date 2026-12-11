using Atlas.Common.ApplicationInsights;
using Atlas.HlaMetadataDictionary.Test.IntegrationTests.DependencyInjection;
using Atlas.MultipleAlleleCodeDictionary.Settings;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using static Atlas.Common.Utils.Extensions.DependencyInjectionUtils;
using DataRefreshStartup = Atlas.MatchingAlgorithm.Functions.DataRefresh.Startup;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;

/// <summary>
/// The Data Refresh function app in the test process: the services its <c>Program</c> registers (through the same
/// <c>Startup</c> methods), its local settings template, and the trigger adapter in place of the Functions host. The
/// settings are read once, when the host is built, as in Azure: a test that needs other settings builds another host.
/// <para>
/// Not registered, because they need the Functions host: <c>ConfigureFunctionsApplicationInsights</c> (the function
/// invocation telemetry) and the ASP.NET Core integration of <c>ConfigureFunctionsWebApplication</c>.
/// </para>
/// <para>
/// Only the HLA metadata dictionary and the MAC dictionary are substituted, with the file-backed ones of the integration
/// tests (HLA nomenclature version 3330): there is no copy of the real dictionaries for the containers.
/// </para>
/// </summary>
internal sealed class DataRefreshFunctionsHost : IAsyncDisposable
{
    private const string AppFolder = "Apps/DataRefresh";

    private readonly IHost host;
    private readonly TimeSpan stopTimeout;

    private DataRefreshFunctionsHost(IHost host, FunctionTriggerAdapter adapter, string telemetryPath, TimeSpan stopTimeout)
    {
        this.host = host;
        this.stopTimeout = stopTimeout;
        Adapter = adapter;
        TelemetryPath = telemetryPath;
    }

    public FunctionTriggerAdapter Adapter { get; }

    /// <summary>The telemetry the app would have sent to Application Insights.</summary>
    public string TelemetryPath { get; }

    public IServiceProvider Services => host.Services;

    /// <param name="stopTimeout">How long the host may take to stop: a function that ignores its cancellation token would
    /// otherwise keep the test waiting.</param>
    public static async Task<DataRefreshFunctionsHost> Start(
        IReadOnlyDictionary<string, string> settings,
        string telemetryPath,
        TimeSpan stopTimeout)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(TemplateSettings())
            .AddInMemoryCollection(settings)
            .Build();

        var hostJson = HostJson.Read(Path.Combine(AppContext.BaseDirectory, AppFolder, "host.json"));
        var functions = FunctionCatalog.Read(typeof(DataRefreshStartup).Assembly, configuration, hostJson);
        var telemetry = new TelemetryFileChannel(telemetryPath, "DataRefresh");

        var host = new HostBuilder()
            .ConfigureAppConfiguration(builder => builder.AddConfiguration(configuration))
            .ConfigureServices(services =>
            {
                // As the app's Program.
                DataRefreshStartup.ConfigureSerialization(services);
                services.AddSingleton<ITelemetryChannel>(telemetry);
                services.AddApplicationInsightsTelemetryWorkerService();

                DataRefreshStartup.Configure(services);

                // After the app's registrations, so that these replace them.
                services.RegisterFileBasedHlaMetadataDictionaryForTesting(
                    OptionsReaderFor<ApplicationInsightsSettings>(),
                    OptionsReaderFor<MacDictionarySettings>());

                services.AddSingleton(sp => new FunctionTriggerAdapter(
                    functions,
                    sp,
                    configuration,
                    hostJson,
                    // The serializer the Functions host binds message bodies with.
                    sp.GetRequiredService<IOptions<WorkerOptions>>().Value.Serializer,
                    sp.GetRequiredService<ILogger<FunctionTriggerAdapter>>()));
                services.AddHostedService(sp => sp.GetRequiredService<FunctionTriggerAdapter>());
            })
            // After ConfigureServices, as in the app's Program: it removes the filter rule of the Application Insights
            // logger that AddApplicationInsightsTelemetryWorkerService adds, and the filter options are configured in order.
            .ConfigureLogging(DataRefreshStartup.ConfigureLogging)
            // Not ValidateOnBuild: the MVC services that the app registers for its HTTP results need the web host of the
            // Functions host to be validated. Atlas.DependencyInjection.Test validates the registrations of the app.
            .UseDefaultServiceProvider(options => options.ValidateScopes = true)
            .Build();

        await host.StartAsync();
        return new DataRefreshFunctionsHost(host, host.Services.GetRequiredService<FunctionTriggerAdapter>(), telemetryPath, stopTimeout);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(stopTimeout);
            await host.StopAsync(timeout.Token);
        }
        finally
        {
            // The provider disposes the adapter, which only disposes asynchronously.
            await ((IAsyncDisposable)host).DisposeAsync();
        }
    }

    /// <summary>
    /// The app's <c>local.settings.template.json</c>: the values the app is developed and tested with. The tests set
    /// the connection strings, the topics and anything else that a test depends on, on top of it.
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> TemplateSettings()
    {
        var template = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, AppFolder, "local.settings.template.json")));

        // The explicit conversion uses the invariant culture: ToString() can write 0.001 as "0,001", which the
        // configuration binder cannot read.
        var values = ((JObject)template["Values"])!.Properties()
            .Select(property => new KeyValuePair<string, string>(property.Name, (string)property.Value));
        var connectionStrings = ((JObject)template["ConnectionStrings"])!.Properties()
            .Select(property => new KeyValuePair<string, string>($"ConnectionStrings:{property.Name}", (string)property.Value));

        return values.Concat(connectionStrings);
    }
}
