extern alias PrecomputeWorker;

using Atlas.Common.ApplicationInsights;
using Atlas.HlaMetadataDictionary.Test.IntegrationTests.DependencyInjection;
using Atlas.MultipleAlleleCodeDictionary.Settings;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Atlas.Common.Utils.Extensions.DependencyInjectionUtils;

using WorkerProgram = PrecomputeWorker::Program;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;

/// <summary>
/// The precompute worker in the test process, started from its own <c>Program</c> and appsettings.json, with the
/// settings of the test on top. As in Azure, the worker reads its settings once: a new revision of the container app is a
/// new host here.
/// </summary>
internal sealed class PrecomputeWorkerHost : IAsyncDisposable
{
    private const string AppFolder = "Apps/PrecomputeWorker";

    private readonly WebApplicationFactory<WorkerProgram> factory;

    private PrecomputeWorkerHost(WebApplicationFactory<WorkerProgram> factory)
    {
        this.factory = factory;
    }

    public IServiceProvider Services => factory.Services;

    /// <param name="settings">The settings of the test, on top of the worker's appsettings.json.</param>
    /// <param name="telemetryPath">The file that gets the worker's telemetry.</param>
    /// <param name="replaceServices">Replaces services of the worker, after the test's own substitutes, or null.</param>
    public static PrecomputeWorkerHost Start(
        IReadOnlyDictionary<string, string> settings,
        string telemetryPath,
        Action<IServiceCollection> replaceServices = null)
    {
        var telemetry = new TelemetryFileChannel(telemetryPath, "PrecomputeWorker");

        var factory = new WebApplicationFactory<WorkerProgram>().WithWebHostBuilder(builder =>
        {
            // The worker's appsettings.json is copied next to the tests; the project folder is not there in the pipeline.
            builder.UseContentRoot(Path.Combine(AppContext.BaseDirectory, AppFolder));
            // The worker's logging is its own: the levels of its appsettings.json.
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(settings));
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<ITelemetryChannel>(telemetry);
                services.RegisterFileBasedHlaMetadataDictionaryForTesting(
                    OptionsReaderFor<ApplicationInsightsSettings>(),
                    OptionsReaderFor<MacDictionarySettings>());
                replaceServices?.Invoke(services);
            });
        });

        // The host starts with the first use of the factory: the worker begins to read its subscription.
        _ = factory.Services;
        return new PrecomputeWorkerHost(factory);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await factory.DisposeAsync();
        }
        catch (ArgumentException exception) when (exception.Message.Contains("handler has not been previously assigned"))
        {
            // WebApplicationFactory can stop the host twice when it is disposed, and the second StopAsync of
            // DonorGenotypePrecomputationWorker removes its Service Bus handlers again, which throws. The host is stopped
            // by then. In Azure the host stops the worker once.
        }
    }
}
