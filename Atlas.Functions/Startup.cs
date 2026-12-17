using Atlas.Client.Models.SupportMessages;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.AzureStorage.Blob;
using Atlas.Common.Caching;
using Atlas.Common.Notifications;
using Atlas.Common.ServiceBus;
using Atlas.Common.ServiceBus.DependencyInjection;
using Atlas.Common.ServiceBus.Monitoring;
using Atlas.Functions.ApplicationInsights;
using Atlas.Functions.Config;
using Atlas.Functions.Services;
using Atlas.Functions.Services.BlobStorageClients;
using Atlas.Functions.Services.DataState;
using Atlas.Functions.Services.MatchCategories;
using Atlas.Functions.Services.ServiceBusMonitoring;
using Atlas.Functions.Settings;
using Atlas.HlaMetadataDictionary.ExternalInterface.DependencyInjection;
using Atlas.HlaMetadataDictionary.ExternalInterface.Settings;
using Atlas.MatchingAlgorithm.DependencyInjection;
using Atlas.MatchPrediction.Data.Context;
using Atlas.MatchPrediction.Data.Repositories;
using Atlas.MatchPrediction.ExternalInterface;
using Atlas.MatchPrediction.ExternalInterface.DependencyInjection;
using Atlas.MatchPrediction.ExternalInterface.Models;
using Atlas.MultipleAlleleCodeDictionary.ExternalInterface.DependencyInjection;
using Atlas.MultipleAlleleCodeDictionary.Settings;
using Atlas.SearchTracking.Common.Clients;
using Atlas.SearchTracking.Common.DependencyInjection;
using Atlas.SearchTracking.Common.Dispatchers;
using Atlas.SearchTracking.Common.Settings.ServiceBus;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using static Atlas.Common.Utils.Extensions.DependencyInjectionUtils;
using AzureStorageSettings = Atlas.MatchingAlgorithm.Settings.Azure.AzureStorageSettings;
using MessagingServiceBusSettings = Atlas.MatchingAlgorithm.Settings.ServiceBus.MessagingServiceBusSettings;

namespace Atlas.Functions
{
    internal static class Startup
    {
        public static void Configure(IServiceCollection services)
        {
            RegisterSettings(services);

            services.AddHealthChecks();
            SwashBuckleStartup.Configure(services);

            RegisterTopLevelFunctionServices(services);

            services.RegisterServiceBusAsKeyedServices(
                typeof(Settings.MessagingServiceBusSettings),
                sp => sp.GetRequiredService<IOptions<Settings.MessagingServiceBusSettings>>().Value.ConnectionString);

            services.RegisterNotificationSender(
                OptionsReaderFor<NotificationsServiceBusSettings>(),
                OptionsReaderFor<ApplicationInsightsSettings>()
            );

            services.RegisterMacDictionary(
                OptionsReaderFor<ApplicationInsightsSettings>(),
                OptionsReaderFor<MacDictionarySettings>()
            );

            services.RegisterMacImport(
                OptionsReaderFor<ApplicationInsightsSettings>(),
                OptionsReaderFor<MacDictionarySettings>(),
                OptionsReaderFor<MacDownloadSettings>()
            );

            services.RegisterMatchPredictionAlgorithm(
                OptionsReaderFor<ApplicationInsightsSettings>(),
                OptionsReaderFor<HlaMetadataDictionarySettings>(),
                OptionsReaderFor<MacDictionarySettings>(),
                OptionsReaderFor<NotificationsServiceBusSettings>(),
                OptionsReaderFor<MatchPrediction.ExternalInterface.Settings.AzureStorageSettings>(),
                OptionsReaderFor<MatchPrediction.ExternalInterface.Settings.GenotypeImputationSettings>(),
                ConnectionStringReader("MatchPrediction:Sql")
            );

            // Search reads and stores precomputed donor genotype sets in the transient matching databases (ATL-221).
            // After RegisterMatchPredictionAlgorithm, whose no-op reader and writer this replaces.
            services.RegisterPrecomputedDonorGenotypeSetAccess(
                ConnectionStringReader("Matching:Sql:Persistent"),
                ConnectionStringReader("Matching:Sql:A"),
                ConnectionStringReader("Matching:Sql:B")
            );

            // Off unless MatchPrediction:GenotypeSetReadRecording:Enabled is set: records the donor inputs each batch would
            // read precomputed sets for, for the ATL-347 cache measurement (ATL-571). After RegisterMatchPredictionAlgorithm,
            // whose no-op this replaces.
            services.RegisterGenotypeSetReadRecording(
                OptionsReaderFor<MatchPrediction.ExternalInterface.Settings.GenotypeSetReadRecordingSettings>());

            // This app caches HLA Metadata Dictionary data, so it has to be told when the dictionary is recreated.
            services.RegisterHlaMetadataDictionaryCacheInvalidation();

            services.RegisterDistributedCacheTypes(OptionsReaderFor<DistributedCacheSettings>());

            RegisterServiceBusMonitoring(services);
            RegisterAtlasDataState(services);
        }

        private static void RegisterAtlasDataState(IServiceCollection services)
        {
            services.AddScoped<IAtlasDataStateReporter, AtlasDataStateReporter>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<ITelemetryInitializer, AtlasDataStateTelemetryInitializer>());
        }

        // The counts come through Azure Resource Manager, as the app's managed identity. The peek needs only the Listen
        // right, so this app does not need the Manage right.
        private static void RegisterServiceBusMonitoring(IServiceCollection services)
        {
            services.RegisterServiceBusSubscriptionReader(sp =>
            {
                var settings = sp.GetRequiredService<IOptions<ServiceBusMonitoringSettings>>().Value;
                return new ServiceBusSubscriptionReaderSettings
                {
                    NamespaceResourceId = settings.NamespaceResourceId,
                    ManagedIdentityClientId = settings.ManagedIdentityClientId,
                    PeekConnectionString = settings.PeekConnectionString,
                };
            });
            services.TryAddSingleton(TimeProvider.System);
            services.AddSingleton<IServiceBusSubscriptionMetrics, ServiceBusSubscriptionMetrics>();
            services.AddScoped<IServiceBusSubscriptionProbe, ServiceBusSubscriptionProbe>();
        }

        private static void RegisterSettings(IServiceCollection services)
        {
            // Atlas Function settings
            services.RegisterAsOptions<Settings.AzureStorageSettings>("AtlasFunction:AzureStorage");
            services.RegisterAsOptions<Settings.MessagingServiceBusSettings>("AtlasFunction:MessagingServiceBus");
            services.RegisterAsOptions<Settings.OrchestrationSettings>("AtlasFunction:Orchestration");
            services.RegisterAsOptions<ServiceBusMonitoringSettings>("ServiceBusMonitoring");

            // Shared settings
            services.RegisterAsOptions<ApplicationInsightsSettings>("ApplicationInsights");
            services.RegisterAsOptions<DistributedCacheSettings>("DistributedCache");
            services.RegisterAsOptions<NotificationsServiceBusSettings>("NotificationsServiceBus");
            services.RegisterAsOptions<SearchTrackingServiceBusSettings>("SearchTrackingServiceBus");

            // Dictionary components
            services.RegisterAsOptions<HlaMetadataDictionarySettings>("HlaMetadataDictionary");
            services.RegisterAsOptions<MacDictionarySettings>("MacDictionary");
            services.RegisterAsOptions<MacDownloadSettings>("MacDictionary:Download");

            // Matching Algorithm
            services.RegisterAsOptions<AzureStorageSettings>("Matching:AzureStorage");
            services.RegisterAsOptions<MessagingServiceBusSettings>("Matching:MessagingServiceBus");

            // Match Prediction Algorithm
            services.RegisterAsOptions<MatchPrediction.ExternalInterface.Settings.AzureStorageSettings>("MatchPrediction:AzureStorage");
            services.RegisterAsValidatedOptions<MatchPrediction.ExternalInterface.Settings.HaplotypeFrequencySetCacheSettings>("HaplotypeFrequencySetCache");
            services.RegisterAsOptions<MatchPrediction.ExternalInterface.Settings.GenotypeImputationSettings>("MatchPrediction:GenotypeImputation");
            services.RegisterAsOptions<MatchPrediction.ExternalInterface.Settings.GenotypeSetReadRecordingSettings>("MatchPrediction:GenotypeSetReadRecording");
        }

        private static void RegisterTopLevelFunctionServices(IServiceCollection services)
        {
            RegisterSearchLogger(services);

            RegisterMatchPredictionSearchTracking(services, OptionsReaderFor<SearchTrackingServiceBusSettings>());

            RegisterMatchPredictionDatabase(services);

            services.AddScoped<IMatchPredictionInputBuilder, MatchPredictionInputBuilder>();
            services.AddScoped<IResultsCombiner, ResultsCombiner>(sp =>
            {
                var logger = sp.GetService<ISearchLogger<SearchLoggingContext>>();
                var options = sp.GetService<IOptions<Settings.AzureStorageSettings>>();
                var connectionString = options.Value.MatchPredictionConnectionString;
                var downloader = new BlobDownloader(connectionString, logger);
                var matchCategoryService = new PositionalMatchCategoryService(new PositionalMatchCategoryOrientator());
                return new ResultsCombiner(options, logger, downloader, matchCategoryService);
            });
            services.AddScoped<ISearchCompletionMessageSender, SearchCompletionMessageSender>();
            services.AddScoped<IParallelMatchPredictionCompletionService, ParallelMatchPredictionCompletionService>();
            services.AddScoped<ISearchResultsBlobStorageClient, SearchResultsBlobStorageClient>(sp =>
            {
                var settings = sp.GetService<IOptions<Settings.AzureStorageSettings>>().Value;
                var logger = sp.GetService<IAtlasLogger>();
                return new SearchResultsBlobStorageClient(settings.MatchingConnectionString, logger);
            });

            services.AddScoped<IMatchingResultsDownloader, MatchingResultsDownloader>(sp =>
            {
                var logger = sp.GetService<ISearchLogger<SearchLoggingContext>>();
                var options = sp.GetService<IOptions<Settings.AzureStorageSettings>>();
                var connectionString = options.Value.MatchingConnectionString;
                var downloader = new BlobDownloader(connectionString, logger);
                return new MatchingResultsDownloader(options, downloader, logger);
            });
            services.AddScoped<IMatchPredictionRequestBlobClient, MatchPredictionRequestBlobClient>();

            // IBlobDownloader keyed to the match-prediction storage account – used by the parallel aggregator
            // to download per-batch IReadOnlyDictionary<int,string> blobs published by the ACA Worker.
            services.AddScoped<IBlobDownloader>(sp =>
            {
                var logger = sp.GetService<ISearchLogger<SearchLoggingContext>>();
                var options = sp.GetService<IOptions<Settings.AzureStorageSettings>>();
                return new BlobDownloader(options.Value.MatchPredictionConnectionString, logger);
            });

            services.AddScoped<IMessageBatchPublisher<ParallelMatchPredictionBatchRequest>, MessageBatchPublisher<ParallelMatchPredictionBatchRequest>>(sp =>
            {
                var settings = sp.GetRequiredService<IOptions<Settings.MessagingServiceBusSettings>>().Value;
                var logger = sp.GetService<IAtlasLogger>();
                var topicClientFactory = sp.GetRequiredKeyedService<ITopicClientFactory>(typeof(Settings.MessagingServiceBusSettings));
                return new MessageBatchPublisher<ParallelMatchPredictionBatchRequest>(
                    topicClientFactory,
                    settings.ParallelMatchPredictionRequestsTopic,
                    settings.SendRetryCount,
                    settings.SendRetryCooldownSeconds,
                    logger,
                    MatchPredictionMessageProperties.ForParallelBatchRequest);
            });

        services.AddSingleton(sp => AutoMapperConfig.CreateMapper(
            sp.GetRequiredService<IConfiguration>()["AutoMapper:LicenseKey"] ?? throw new InvalidOperationException("AutoMapper license key is required"),
            sp.GetRequiredService<ILoggerFactory>()));
    }

        private static void RegisterMatchPredictionDatabase(IServiceCollection services)
        {
            services.AddDbContext<MatchPredictionContext>((sp, options) =>
            {
                options.UseSqlServer(
                    ConnectionStringReader("MatchPrediction:Sql")(sp),
                    sqlOptions => sqlOptions
                        .EnableRetryOnFailure(5, TimeSpan.FromSeconds(5), null)
                        .CommandTimeout((int)TimeSpan.FromMinutes(10).TotalSeconds));
            });

            services.AddScoped<IParallelMatchPredictionRepository, ParallelMatchPredictionRepository>();
        }

        private static void RegisterSearchLogger(IServiceCollection services)
        {
            services.AddApplicationInsightsTelemetryWorkerService();
            services.AddScoped<SearchLoggingContext>();
            services.AddScoped(typeof(ISearchLogger<>), typeof(SearchLogger<>));
        }

        private static void RegisterMatchPredictionSearchTracking(
            this IServiceCollection services,
            Func<IServiceProvider, SearchTrackingServiceBusSettings> fetchSearchTrackingServiceBusSettings)
        {
            services.MakeSettingsAvailableForUse(fetchSearchTrackingServiceBusSettings);

            services.AddScoped<IMatchPredictionSearchTrackingDispatcher, MatchPredictionSearchTrackingDispatcher>();
            services.RegisterSearchTrackingServiceBusClient();
            services.RegisterSearchTrackingEventTelemetry();
        }
    }
}