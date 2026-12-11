using Atlas.MatchingAlgorithm.Functions.DataRefresh;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication(builder => Startup.ConfigureSerialization(builder.Services))
    .ConfigureServices(services => {
        services.AddApplicationInsightsTelemetryWorkerService();
        services.ConfigureFunctionsApplicationInsights();


        Startup.Configure(services);
    })
    .ConfigureLogging(Startup.ConfigureLogging)
    .Build();

host.Run();
