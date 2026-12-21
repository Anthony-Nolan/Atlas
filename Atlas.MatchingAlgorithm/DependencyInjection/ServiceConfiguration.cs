using Atlas.Client.Models.Search.Results.Matching;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.AzureStorage.Blob;
using Atlas.Common.Caching;
using Atlas.Common.FeatureManagement;
using Atlas.Common.GeneticData.Hla.Services;
using Atlas.Common.Matching.Services;
using Atlas.Common.Notifications;
using Atlas.Common.ServiceBus;
using Atlas.Common.ServiceBus.DependencyInjection;
using Atlas.DonorImport.ExternalInterface;
using Atlas.DonorImport.ExternalInterface.DependencyInjection;
using Atlas.DonorImport.Services.DonorUpdates;
using Atlas.HlaMetadataDictionary.ExternalInterface.DependencyInjection;
using Atlas.HlaMetadataDictionary.ExternalInterface.Settings;
using Atlas.MatchingAlgorithm.ApplicationInsights;
using Atlas.MatchingAlgorithm.ApplicationInsights.ContextAwareLogging;
using Atlas.MatchingAlgorithm.Clients.AzureManagement;
using Atlas.MatchingAlgorithm.Clients.ServiceBus;
using Atlas.MatchingAlgorithm.Config;
using Atlas.MatchingAlgorithm.Data.Persistent.Context;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using Atlas.MatchingAlgorithm.Services.AzureManagement;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders.TransientSqlDatabase;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders.TransientSqlDatabase.ConnectionStringProviders;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders.TransientSqlDatabase.RepositoryFactories;
using Atlas.MatchingAlgorithm.Services.DataRefresh;
using Atlas.MatchingAlgorithm.Services.DataRefresh.DonorImport;
using Atlas.MatchingAlgorithm.Services.DataRefresh.HlaProcessing;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Notifications;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Precompute;
using Atlas.MatchingAlgorithm.Services.Debug.Precompute;
using Atlas.MatchingAlgorithm.Services.DonorManagement;
using Atlas.MatchingAlgorithm.Services.Donors;
using Atlas.MatchingAlgorithm.Services.Search;
using Atlas.MatchingAlgorithm.Services.Search.Matching;
using Atlas.MatchingAlgorithm.Services.Search.Precompute;
using Atlas.MatchingAlgorithm.Services.Search.Scoring;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.Aggregation;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.AntigenMatching;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.Confidence;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.Grading;
using Atlas.MatchingAlgorithm.Services.Search.Scoring.Ranking;
using Atlas.MatchingAlgorithm.Services.Utility;
using Atlas.MatchingAlgorithm.Settings;
using Atlas.MatchingAlgorithm.Settings.Azure;
using Atlas.MatchingAlgorithm.Settings.ServiceBus;
using Atlas.MatchPrediction.ExternalInterface.DependencyInjection;
using Atlas.MatchPrediction.Services.Precompute;
using GenotypeImputationSettings = Atlas.MatchPrediction.ExternalInterface.Settings.GenotypeImputationSettings;
using Atlas.MultipleAlleleCodeDictionary.Settings;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.FeatureManagement;
using System;
using Atlas.MatchingAlgorithm.Models;
using Atlas.SearchTracking.Common.Clients;
using Atlas.SearchTracking.Common.DependencyInjection;
using static Atlas.Common.Utils.Extensions.DependencyInjectionUtils;
using Atlas.SearchTracking.Common.Settings.ServiceBus;

namespace Atlas.MatchingAlgorithm.DependencyInjection
{
    public static class ServiceConfiguration
    {
        /// <summary>
        /// Register everything needed to perform ongoing donor management of the matching algorithm's data store.
        /// </summary>
        public static void RegisterDonorManagement(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, AzureStorageSettings> fetchAzureStorageSettings,
            Func<IServiceProvider, DonorManagementSettings> fetchDonorManagementSettings,
            Func<IServiceProvider, HlaMetadataDictionarySettings> fetchHlaMetadataDictionarySettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings,
            Func<IServiceProvider, NotificationsServiceBusSettings> fetchNotificationsServiceBusSettings,
            Func<IServiceProvider, string> fetchPersistentSqlConnectionString,
            Func<IServiceProvider, string> fetchTransientASqlConnectionString,
            Func<IServiceProvider, string> fetchTransientBSqlConnectionString,
            Func<IServiceProvider, string> fetchDonorImportSqlConnectionString
        )
        {
            services.RegisterCommonServices(
                fetchApplicationInsightsSettings,
                fetchAzureStorageSettings,
                fetchMessagingServiceBusSettings,
                fetchNotificationsServiceBusSettings,
                fetchPersistentSqlConnectionString,
                fetchTransientASqlConnectionString,
                fetchTransientBSqlConnectionString
            );

            services.RegisterCommonImportServices();

            services.RegisterHlaMetadataDictionary(fetchHlaMetadataDictionarySettings, fetchApplicationInsightsSettings, fetchMacDictionarySettings);

            services.RegisterDonorManagementServices(fetchDonorManagementSettings, fetchMessagingServiceBusSettings, fetchDonorImportSqlConnectionString);
        }

        /// <summary>
        /// Register everything needed to perform a full data refresh of the matching algorithm's data store.
        /// </summary>
        public static void RegisterDataRefresh(
            this IServiceCollection services,
            Func<IServiceProvider, AzureAuthenticationSettings> fetchAzureAuthenticationSettings,
            Func<IServiceProvider, AzureDatabaseManagementSettings> fetchAzureDatabaseManagementSettings,
            Func<IServiceProvider, DataRefreshSettings> fetchDataRefreshSettings,
            Func<IServiceProvider, DonorGenotypePrecomputationSettings> fetchDonorGenotypePrecomputationSettings,
            Func<IServiceProvider, DonorGenotypePrecomputationSwitchSettings> fetchDonorGenotypePrecomputationSwitchSettings,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, AzureStorageSettings> fetchAzureStorageSettings,
            Func<IServiceProvider, HlaMetadataDictionarySettings> fetchHlaMetadataDictionarySettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings,
            Func<IServiceProvider, NotificationsServiceBusSettings> fetchNotificationsServiceBusSettings,
            Func<IServiceProvider, DonorManagementSettings> fetchDonorManagementSettings,
            Func<IServiceProvider, string> fetchPersistentSqlConnectionString,
            Func<IServiceProvider, string> fetchTransientASqlConnectionString,
            Func<IServiceProvider, string> fetchTransientBSqlConnectionString,
            Func<IServiceProvider, string> fetchDonorImportSqlConnectionString)
        {
            services.RegisterCommonServices(
                fetchApplicationInsightsSettings,
                fetchAzureStorageSettings,
                fetchMessagingServiceBusSettings,
                fetchNotificationsServiceBusSettings,
                fetchPersistentSqlConnectionString,
                fetchTransientASqlConnectionString,
                fetchTransientBSqlConnectionString
            );

            services.RegisterCommonImportServices();

            services.RegisterHlaMetadataDictionary(fetchHlaMetadataDictionarySettings, fetchApplicationInsightsSettings, fetchMacDictionarySettings);

            services.RegisterDonorReader(fetchDonorImportSqlConnectionString);

            services.RegisterDataRefreshServices(
                fetchAzureAuthenticationSettings,
                fetchAzureDatabaseManagementSettings,
                fetchDataRefreshSettings,
                fetchDonorGenotypePrecomputationSettings,
                fetchDonorGenotypePrecomputationSwitchSettings,
                fetchDonorManagementSettings,
                fetchMessagingServiceBusSettings,
                fetchDonorImportSqlConnectionString
            );
        }

        /// <summary>
        /// Register everything needed to perform searches.
        /// </summary>
        public static void RegisterSearch(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, AzureStorageSettings> fetchAzureStorageSettings,
            Func<IServiceProvider, HlaMetadataDictionarySettings> fetchHlaMetadataDictionarySettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings,
            Func<IServiceProvider, SearchTrackingServiceBusSettings> fetchSearchTrackingServiceBusSettings,
            Func<IServiceProvider, NotificationsServiceBusSettings> fetchNotificationsServiceBusSettings,
            Func<IServiceProvider, MatchingConfigurationSettings> fetchMatchingConfigurationSettings,
            Func<IServiceProvider, ScoringCacheSettings> fetchScoringCacheSettings,
            Func<IServiceProvider, string> fetchPersistentSqlConnectionString,
            Func<IServiceProvider, string> fetchTransientASqlConnectionString,
            Func<IServiceProvider, string> fetchTransientBSqlConnectionString,
            Func<IServiceProvider, string> fetchDonorImportSqlConnectionString)
        {
            services.RegisterCommonServices(
                fetchApplicationInsightsSettings,
                fetchAzureStorageSettings,
                fetchMessagingServiceBusSettings,
                fetchNotificationsServiceBusSettings,
                fetchPersistentSqlConnectionString,
                fetchTransientASqlConnectionString,
                fetchTransientBSqlConnectionString
            );

            services.RegisterDonorReader(fetchDonorImportSqlConnectionString);

            services.RegisterHlaMetadataDictionary(fetchHlaMetadataDictionarySettings, fetchApplicationInsightsSettings, fetchMacDictionarySettings);

            services.RegisterSearchServices(fetchMatchingConfigurationSettings, fetchScoringCacheSettings);

            // For the SearchServiceBusClient that RegisterSearchServices registers.
            services.RegisterServiceBusAsKeyedServices(
                typeof(MessagingServiceBusSettings),
                sp => fetchMessagingServiceBusSettings(sp).ConnectionString);

            services.MakeSettingsAvailableForUse(fetchSearchTrackingServiceBusSettings);
        }

        /// <summary>
        /// Register everything needed to perform searches for Matching Algorithm.
        /// </summary>
        public static void RegisterSearchForMatchingAlgorithm(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, AzureStorageSettings> fetchAzureStorageSettings,
            Func<IServiceProvider, HlaMetadataDictionarySettings> fetchHlaMetadataDictionarySettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings,
            Func<IServiceProvider, SearchTrackingServiceBusSettings> fetchSearchTrackingServiceBusSettings,
            Func<IServiceProvider, NotificationsServiceBusSettings> fetchNotificationsServiceBusSettings,
            Func<IServiceProvider, MatchingConfigurationSettings> fetchMatchingConfigurationSettings,
            Func<IServiceProvider, ScoringCacheSettings> fetchScoringCacheSettings,
            Func<IServiceProvider, string> fetchPersistentSqlConnectionString,
            Func<IServiceProvider, string> fetchTransientASqlConnectionString,
            Func<IServiceProvider, string> fetchTransientBSqlConnectionString,
            Func<IServiceProvider, string> fetchDonorImportSqlConnectionString)
        {
            services.RegisterSearch(
                fetchApplicationInsightsSettings,
                fetchAzureStorageSettings,
                fetchHlaMetadataDictionarySettings,
                fetchMacDictionarySettings,
                fetchMessagingServiceBusSettings,
                fetchSearchTrackingServiceBusSettings,
                fetchNotificationsServiceBusSettings,
                fetchMatchingConfigurationSettings,
                fetchScoringCacheSettings,
                fetchPersistentSqlConnectionString,
                fetchTransientASqlConnectionString,
                fetchTransientBSqlConnectionString,
                fetchDonorImportSqlConnectionString
            );

            services.RegisterMatchingAlgorithmSpecificServices(fetchAzureStorageSettings);
        }


        /// <summary>
        /// Register services only needed for Data Refresh, and not for matching or donor management
        /// </summary>
        private static void RegisterDataRefreshServices(
            this IServiceCollection services,
            Func<IServiceProvider, AzureAuthenticationSettings> fetchAzureAuthenticationSettings,
            Func<IServiceProvider, AzureDatabaseManagementSettings> fetchAzureDatabaseManagementSettings,
            Func<IServiceProvider, DataRefreshSettings> fetchDataRefreshSettings,
            Func<IServiceProvider, DonorGenotypePrecomputationSettings> fetchDonorGenotypePrecomputationSettings,
            Func<IServiceProvider, DonorGenotypePrecomputationSwitchSettings> fetchDonorGenotypePrecomputationSwitchSettings,
            Func<IServiceProvider, DonorManagementSettings> fetchDonorManagementSettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings,
            Func<IServiceProvider, string> fetchDonorImportSqlConnectionString)
        {
            // The last step of the Data Refresh is applying a backlog of donor updates - so it needs to know how to perform queued donor updates as well.
            services.RegisterDonorManagementServices(fetchDonorManagementSettings, fetchMessagingServiceBusSettings, fetchDonorImportSqlConnectionString);

            services.RegisterSettingsForDataRefresh(
                fetchAzureAuthenticationSettings,
                fetchAzureDatabaseManagementSettings,
                fetchDataRefreshSettings,
                fetchDonorGenotypePrecomputationSettings,
                fetchDonorGenotypePrecomputationSwitchSettings,
                fetchMessagingServiceBusSettings
            );

            // Azure interaction services
            services.AddScoped<IThreadSleeper, ThreadSleeper>();
            services.AddScoped<IAzureDatabaseManagementClient, AzureDatabaseManagementClient>();
            services.AddScoped<IAzureAuthenticationClient, AzureAuthenticationClient>();
            services.AddScoped<IAzureDatabaseManager, AzureDatabaseManager>();
            services.AddScoped<IAzureDatabaseNameProvider, AzureDatabaseNameProvider>();

            // Data Refresh services
            services.AddScoped<IDataRefreshRequester, DataRefreshRequester>();
            services.AddScoped<IDataRefreshOrchestrator, DataRefreshOrchestrator>();
            services.AddScoped<IDataRefreshRunner, DataRefreshRunner>();
            services.AddScoped<IDataRefreshSupportNotificationSender, DataRefreshSupportNotificationSender>();
            services.AddScoped<IDataRefreshCompletionNotifier, DataRefreshCompletionNotifier>();
            services.AddScoped<IDataRefreshCleanupService, DataRefreshCleanupService>();
            services.AddScoped<IDataRefreshWatchdog, DataRefreshWatchdog>();
            services.AddScoped<IDataRefreshServiceBusClient, DataRefreshServiceBusClient>();
            services.AddScoped<IDataRefreshManualDecisionEvents, DataRefreshManualDecisionEvents>();
            services.AddScoped<IDataRefreshEvents, DataRefreshEvents>();
            services.TryAddEnumerable(ServiceDescriptor.Singleton<ITelemetryInitializer, DataRefreshEventsTelemetryInitializer>());
            services.AddScoped<IPausedDataRefreshResolver, PausedDataRefreshResolver>();

            services.AddScoped<IHlaProcessor, HlaProcessor>();
            services.AddScoped<IDonorImporter, DonorImporter>();

            services.RegisterDonorGenotypePrecomputationServices(fetchDataRefreshSettings, fetchDonorGenotypePrecomputationSettings);
        }

        /// <summary>
        /// The Data Refresh side of the donor genotype precomputation stage: the stage, the publisher of the batch messages,
        /// the sweeps that the timers of the data refresh app run, and the cancel of the run of a failed refresh. The workers
        /// are registered on their own.
        /// </summary>
        private static void RegisterDonorGenotypePrecomputationServices(
            this IServiceCollection services,
            Func<IServiceProvider, DataRefreshSettings> fetchDataRefreshSettings,
            Func<IServiceProvider, DonorGenotypePrecomputationSettings> fetchDonorGenotypePrecomputationSettings)
        {
            services.AddScoped<IMessageBatchPublisher<DonorGenotypePrecomputationBatchRequest>>(sp =>
            {
                var precomputationSettings = fetchDonorGenotypePrecomputationSettings(sp);
                var dataRefreshSettings = fetchDataRefreshSettings(sp);
                var topicClientFactory = sp.GetRequiredKeyedService<ITopicClientFactory>(typeof(MessagingServiceBusSettings));
                return new MessageBatchPublisher<DonorGenotypePrecomputationBatchRequest>(
                    topicClientFactory,
                    precomputationSettings.RequestsTopic,
                    dataRefreshSettings.SendRetryCount,
                    dataRefreshSettings.SendRetryCooldownSeconds,
                    sp.GetService<IAtlasLogger>());
            });

            services.AddScoped<IDonorGenotypePrecomputationBatchDispatcher, DonorGenotypePrecomputationBatchDispatcher>();
            services.AddScoped<IDonorGenotypePrecomputationSweeper, DonorGenotypePrecomputationSweeper>();
            services.AddScoped<IDonorGenotypePrecomputationRunCanceller, DonorGenotypePrecomputationRunCanceller>();

            services.TryAddSingleton(TimeProvider.System);
            services.AddScoped<IDonorGenotypePrecomputationStage, DonorGenotypePrecomputationStage>();
        }

        /// <summary>
        /// Register the genotype set precompute service, and the value service that it uses.
        /// </summary>
        public static void RegisterSubjectGenotypeSetPrecompute(this IServiceCollection services)
        {
            services.AddScoped<ISubjectGenotypeSetValueService, SubjectGenotypeSetValueService>();
            services.AddScoped<ISubjectGenotypeSetPrecomputeService, SubjectGenotypeSetPrecomputeService>();
        }

        /// <summary>
        /// Makes the differential donor import precompute the genotype sets of the donors it writes (ATL-232). Call it
        /// after <see cref="RegisterDonorManagement"/>: it replaces the no-op precomputer that method registers.
        /// </summary>
        /// <remarks>
        /// Registers the Match Prediction genotype set pipeline, so the host needs its settings: the Match Prediction
        /// SQL connection string (haplotype frequency sets), <see cref="GenotypeImputationSettings"/>, and
        /// <c>IOptions&lt;HaplotypeFrequencySetCacheSettings&gt;</c> and the distributed cache
        /// (<c>RegisterDistributedCacheTypes</c>), which the host registers itself.
        /// The precomputer does nothing when <see cref="DonorGenotypePrecomputationSwitchSettings.Enabled"/> is false.
        /// </remarks>
        public static void RegisterDonorImportGenotypeSetPrecompute(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, HlaMetadataDictionarySettings> fetchHlaMetadataDictionarySettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings,
            Func<IServiceProvider, GenotypeImputationSettings> fetchGenotypeImputationSettings,
            Func<IServiceProvider, DonorGenotypePrecomputationSwitchSettings> fetchDonorGenotypePrecomputationSwitchSettings,
            Func<IServiceProvider, string> fetchMatchPredictionSqlConnectionString)
        {
            services.MakeSettingsAvailableForUse(fetchDonorGenotypePrecomputationSwitchSettings);

            services.RegisterGenotypeSetPipeline(
                fetchApplicationInsightsSettings,
                fetchHlaMetadataDictionarySettings,
                fetchMacDictionarySettings,
                fetchGenotypeImputationSettings,
                fetchMatchPredictionSqlConnectionString);

            services.RegisterSubjectGenotypeSetPrecompute();
            services.Replace(ServiceDescriptor.Scoped<IDonorGenotypeSetPrecomputer, DonorGenotypeSetPrecomputer>());
        }

        /// <summary>
        /// Gives match prediction read and write access to the precomputed genotype sets in the transient databases, for
        /// search (ATL-221). Call it after <c>RegisterMatchPredictionAlgorithm</c>: it replaces the no-op reader and writer
        /// that method registers.
        /// </summary>
        /// <remarks>
        /// Registers only what the reader and writer need - the connection strings, the data refresh history (to find
        /// which database is active) and the genotype set repository - and none of the rest of the matching algorithm,
        /// so a match prediction host needs no matching settings beyond the three SQL connection strings.
        /// </remarks>
        public static void RegisterPrecomputedDonorGenotypeSetAccess(
            this IServiceCollection services,
            Func<IServiceProvider, string> fetchPersistentSqlConnectionString,
            Func<IServiceProvider, string> fetchTransientASqlConnectionString,
            Func<IServiceProvider, string> fetchTransientBSqlConnectionString)
        {
            services.TryAddScoped(sp => new ConnectionStrings
            {
                Persistent = fetchPersistentSqlConnectionString(sp),
                TransientA = fetchTransientASqlConnectionString(sp),
                TransientB = fetchTransientBSqlConnectionString(sp),
            });
            services.TryAddScoped<StaticallyChosenTransientSqlConnectionStringProviderFactory>();
            services.TryAddScoped<ISubjectGenotypeSetRepositoryFactory, SubjectGenotypeSetRepositoryFactory>();

            services.TryAddScoped(sp => new ContextFactory().Create(fetchPersistentSqlConnectionString(sp)));
            services.TryAddScoped<IDataRefreshHistoryRepository, DataRefreshHistoryRepository>();

            services.Replace(ServiceDescriptor.Scoped<IPrecomputedDonorGenotypeSetReader, PrecomputedDonorGenotypeSetReader>());
            services.Replace(ServiceDescriptor.Scoped<IPrecomputedDonorGenotypeSetWriter, PrecomputedDonorGenotypeSetWriter>());
        }

        /// <summary>
        /// The genotype set compute debug endpoint (<see cref="IGenotypeSetDebugService"/>): it imputes a typing or donors
        /// live, and can store the sets in the active transient database. Call it after <see cref="RegisterDataRefresh"/>,
        /// which registers the transient databases, the data refresh history and the repository factories that it reads.
        /// </summary>
        /// <remarks>
        /// Registers the Match Prediction genotype set pipeline, so the host needs its settings: the Match Prediction SQL
        /// connection string (haplotype frequency sets), <see cref="GenotypeImputationSettings"/>, and
        /// <c>IOptions&lt;HaplotypeFrequencySetCacheSettings&gt;</c> and the distributed cache
        /// (<c>RegisterDistributedCacheTypes</c>), which the host registers itself.
        /// </remarks>
        public static void RegisterGenotypeSetDebug(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, HlaMetadataDictionarySettings> fetchHlaMetadataDictionarySettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings,
            Func<IServiceProvider, GenotypeImputationSettings> fetchGenotypeImputationSettings,
            Func<IServiceProvider, DebugSettings> fetchDebugSettings,
            Func<IServiceProvider, string> fetchMatchPredictionSqlConnectionString)
        {
            services.RegisterGenotypeSetPipeline(
                fetchApplicationInsightsSettings,
                fetchHlaMetadataDictionarySettings,
                fetchMacDictionarySettings,
                fetchGenotypeImputationSettings,
                fetchMatchPredictionSqlConnectionString);

            // For a frequency set chosen by its id, which can be inactive.
            services.RegisterHaplotypeFrequenciesReader(fetchMatchPredictionSqlConnectionString);

            services.MakeSettingsAvailableForUse(fetchDebugSettings);
            services.AddScoped<IGenotypeSetDebugService, GenotypeSetDebugService>();
        }

        /// <summary>
        /// Register services only needed for ongoing donor management
        /// </summary>
        private static void RegisterDonorManagementServices(
            this IServiceCollection services,
            Func<IServiceProvider, DonorManagementSettings> fetchDonorManagementSettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings,
            Func<IServiceProvider, string> fetchDonorImportSqlConnectionString)
        {
            var serviceKey = typeof(MessagingServiceBusSettings);
            services.RegisterDonorImportServices(fetchDonorImportSqlConnectionString);

            services.AddScoped<IDonorManagementService, DonorManagementService>();
            // Hosts that run the genotype set pipeline replace this with RegisterDonorImportGenotypeSetPrecompute.
            services.TryAddScoped<IDonorGenotypeSetPrecomputer, NoOpDonorGenotypeSetPrecomputer>();
            services.AddScoped<ISearchableDonorUpdateConverter, SearchableDonorUpdateConverter>();

            services.RegisterServiceBusAsKeyedServices(
                serviceKey,
                connectionStringAccessor: sp => fetchMessagingServiceBusSettings(sp).ConnectionString
                );

            services.AddScoped<IDonorUpdateMessageProcessorFactory, DonorUpdateMessageProcessorFactory>(sp =>
            {
                var factory = sp.GetRequiredKeyedService<IMessageReceiverFactory>(serviceKey);
                return new DonorUpdateMessageProcessorFactory(factory, fetchDonorManagementSettings(sp));
            });

            services.AddScoped<IDonorUpdateProcessor, DonorUpdateProcessor>(sp =>
            {
                var messageProcessorFactory = sp.GetService<IDonorUpdateMessageProcessorFactory>();
                var refreshHistory = sp.GetService<IDataRefreshHistoryRepository>();
                var managementService = sp.GetService<IDonorManagementService>();
                var updateConverter = sp.GetService<ISearchableDonorUpdateConverter>();
                var hlaVersionAccessor = sp.GetService<IActiveHlaNomenclatureVersionAccessor>();
                var logger = sp.GetService<IMatchingAlgorithmImportLogger>();
                var loggingContext = sp.GetService<MatchingAlgorithmImportLoggingContext>();
                var settings = fetchDonorManagementSettings(sp);
                var donorReader = sp.GetService<IDonorReader>();
                var donorUpdatesSaver = sp.GetService<IDonorUpdatesSaver>();

                return new DonorUpdateProcessor(
                    messageProcessorFactory,
                    refreshHistory,
                    managementService,
                    updateConverter,
                    hlaVersionAccessor,
                    settings,
                    logger,
                    loggingContext,
                    donorReader,
                    donorUpdatesSaver);
            });
        }

        /// <summary>
        /// Register services only needed for running searches
        /// </summary>
        private static void RegisterSearchServices(
            this IServiceCollection services,
            Func<IServiceProvider, MatchingConfigurationSettings> fetchMatchingConfigurationSettings,
            Func<IServiceProvider, ScoringCacheSettings> fetchScoringCacheSettings)
        {
            services.RegisterSettingsForMatching(
                fetchMatchingConfigurationSettings,
                fetchScoringCacheSettings
            );

            services.AddScoped<ISearchService, SearchService>();
            services.AddScoped<IMatchCriteriaMapper, MatchCriteriaMapper>();
            services.AddScoped<IMatchingFailureNotificationSender, MatchingFailureNotificationSender>();

            services.AddApplicationInsightsTelemetryWorkerService();
            services.AddScoped<MatchingAlgorithmImportLoggingContext>();
            services.AddScoped<IMatchingAlgorithmImportLogger, MatchingAlgorithmImportLogger>();
            services.AddScoped<MatchingAlgorithmSearchTrackingContext>();
            services.AddScoped<ISearchTrackingEventPublisher, SearchTrackingEventPublisher>();

            // Matching Services
            services.AddScoped<IMatchingService, MatchingService>();
            services.AddScoped<IDonorMatchingService, DonorMatchingService>();
            services.AddScoped<IPerLocusDonorMatchingService, PerLocusDonorMatchingService>();
            services.AddScoped<IMatchFilteringService, MatchFilteringService>();
            services.AddScoped<IMatchCriteriaAnalyser, MatchCriteriaAnalyser>();

            // Scoring Services
            services.AddScoped<IMatchScoringService, MatchScoringService>();
            services.AddScoped<IDonorScoringService, DonorScoringService>();
            services.AddScoped<IGradingService, GradingService>();
            services.AddScoped<IConfidenceService, ConfidenceService>();
            services.AddScoped<IConfidenceCalculator, ConfidenceCalculator>();
            services.AddScoped<IAntigenMatchingService, AntigenMatchingService>();
            services.AddScoped<IAntigenMatchCalculator, AntigenMatchCalculator>();
            services.AddScoped<IRankingService, RankingService>();
            services.AddScoped<IMatchScoreCalculator, MatchScoreCalculator>();
            services.AddScoped<IScoringRequestService, ScoringRequestService>();
            services.AddScoped<IScoreResultAggregator, ScoreResultAggregator>();
            services.AddScoped<IScoringCache, ScoringCache>();
            // Singleton, so that the entries live for the whole process. Also an IHlaVersionedCache, so that the HLA Metadata
            // Dictionary cache invalidation clears them.
            services.TryAddSingleton<IScoringCacheProvider>(sp =>
                new ScoringCacheProvider(sp.GetRequiredService<ScoringCacheSettings>().MaximumEntries));
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHlaVersionedCache, IScoringCacheProvider>(sp =>
                sp.GetRequiredService<IScoringCacheProvider>()));
            services.AddScoped<IDpb1TceGroupMatchCalculator, Dpb1TceGroupMatchCalculator>();

            // Also used for dispatching searches, registered independently in ProjectInterfaceOrchestrationConfiguration.cs
            services.AddScoped<ISearchServiceBusClient, SearchServiceBusClient>();
            services.RegisterSearchTrackingServiceBusClient();
            services.RegisterSearchTrackingEventTelemetry();
            services.AddScoped<ISearchDispatcher, SearchDispatcher>();
            services.AddScoped<ISearchRunner, SearchRunner>();

            // Repositories
            services.AddScoped<IScoringWeightingReader, ScoringWeightingReader>();
            // Singleton: it reads the weightings once per process, through IScoringWeightingReader in its own scope.
            services.AddSingleton<IScoringWeightingRepository, ScoringWeightingRepository>();

            services.RegisterFeatureManager();

        }

        /// <summary>
        /// Feature management, leave it configured even if there is no active feature flags in use
        /// </summary>
        /// <param name="services">Services collection</param>
        private static void RegisterFeatureManager(this IServiceCollection services)
        {
            services.AddAzureAppConfiguration();
            services.AddFeatureManagement();

            services.AddScoped<IAtlasFeatureManager, AtlasFeatureManager>();
        }

        /// <summary>
        /// Register services only needed for running searches
        /// </summary>
        private static void RegisterMatchingAlgorithmSpecificServices(
            this IServiceCollection services,
            Func<IServiceProvider, AzureStorageSettings> fetchAzureStorageSettings)
        {
            services.AddScoped<ISearchResultsBlobStorageClient, SearchResultsBlobStorageClient>(sp =>
            {
                var settings = fetchAzureStorageSettings(sp);
                var logger = sp.GetService<IMatchingAlgorithmSearchLogger>();
                return new SearchResultsBlobStorageClient(settings.ConnectionString, logger);
            });

            services.AddScoped<IManualHlaMetadataDictionaryRefresher, ManualHlaMetadataDictionaryRefresher>();
        }

        /// <summary>
        /// Register any services common to both import pathways - i.e. ongoing donor management and full data refresh
        /// </summary>
        private static void RegisterCommonImportServices(this IServiceCollection services)
        {
            services.AddApplicationInsightsTelemetryWorkerService();
            services.AddScoped<MatchingAlgorithmImportLoggingContext>();
            services.AddScoped<IMatchingAlgorithmImportLogger, MatchingAlgorithmImportLogger>();

            services.AddScoped<IDonorService, DonorService>();
            services.AddScoped<IDonorHlaExpanderFactory, DonorHlaExpanderFactory>();

            services.AddScoped<IFailedDonorsNotificationSender, FailedDonorsNotificationSender>();
            services.AddScoped<IDonorInfoConverter, DonorInfoConverter>();
        }

        /// <summary>
        /// Register services needed in multiple usages of the matching component - across matching, data refresh, and ongoing donor management
        /// </summary>
        private static void RegisterCommonServices(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, AzureStorageSettings> fetchAzureStorageSettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings,
            Func<IServiceProvider, NotificationsServiceBusSettings> fetchNotificationsServiceBusSettings,
            Func<IServiceProvider, string> fetchPersistentSqlConnectionString,
            Func<IServiceProvider, string> fetchTransientASqlConnectionString,
            Func<IServiceProvider, string> fetchTransientBSqlConnectionString
        )
        {
            services.RegisterCommonSettings(
                fetchApplicationInsightsSettings,
                fetchAzureStorageSettings,
                fetchMessagingServiceBusSettings,
                fetchNotificationsServiceBusSettings
            );

            services.AddScoped(sp => new ConnectionStrings
            {
                Persistent = fetchPersistentSqlConnectionString(sp),
                TransientA = fetchTransientASqlConnectionString(sp),
                TransientB = fetchTransientBSqlConnectionString(sp),
            });

            services.AddSingleton(sp => AutoMapperConfig.CreateMapper(
            sp.GetRequiredService<IConfiguration>()["AutoMapper:LicenseKey"] ?? throw new InvalidOperationException("AutoMapper license key is required"),
            sp.GetRequiredService<ILoggerFactory>()));

            services.AddApplicationInsightsTelemetryWorkerService();

            services.RegisterLifeTimeScopedCacheTypes();

            services.AddScoped<ActiveTransientSqlConnectionStringProvider>();
            services.AddScoped<DormantTransientSqlConnectionStringProvider>();
            services.AddScoped<StaticallyChosenTransientSqlConnectionStringProviderFactory>();
            services.AddScoped<IActiveDataRefreshRecordAccessor, ActiveDataRefreshRecordAccessor>();
            services.AddScoped<IActiveDatabaseProvider, ActiveDatabaseProvider>();

            services.RegisterCommonGeneticServices();
            services.RegisterCommonMatchingServices();

            services.AddScoped<IActiveHlaNomenclatureVersionAccessor, ActiveHlaNomenclatureVersionAccessor>();

            services.RegisterNotificationSender(
                OptionsReaderFor<NotificationsServiceBusSettings>(),
                OptionsReaderFor<ApplicationInsightsSettings>()
            );

            // Registered with ActiveRepositoryFactory, which needs the search logger, so that every host can build it.
            services.AddScoped<MatchingAlgorithmSearchLoggingContext>();
            services.AddScoped<IMatchingAlgorithmSearchLogger, MatchingAlgorithmSearchLogger>();
            services.AddScoped<IActiveRepositoryFactory, ActiveRepositoryFactory>();
            services.AddScoped<IDormantRepositoryFactory, DormantRepositoryFactory>();
            services.AddScoped<IStaticallyChosenDatabaseRepositoryFactory, StaticallyChosenDatabaseRepositoryFactory>();

            // Persistent storage
            services.AddScoped(sp => new ContextFactory().Create(fetchPersistentSqlConnectionString(sp)));
            services.AddScoped<IDataRefreshHistoryRepository, DataRefreshHistoryRepository>();
        }

        private static void RegisterDonorImportServices(
            this IServiceCollection services,
            Func<IServiceProvider, string> fetchDonorImportSqlConnectionString
        )
        {
            services.RegisterDonorReader(fetchDonorImportSqlConnectionString);
            services.RegisterDonorUpdateServices(fetchDonorImportSqlConnectionString);
        }

        #region Settings

        private static void RegisterCommonSettings(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, AzureStorageSettings> fetchAzureStorageSettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings,
            Func<IServiceProvider, NotificationsServiceBusSettings> fetchNotificationsServiceBusSettings)
        {
            services.MakeSettingsAvailableForUse(fetchApplicationInsightsSettings);
            services.MakeSettingsAvailableForUse(fetchAzureStorageSettings);
            services.MakeSettingsAvailableForUse(fetchMessagingServiceBusSettings);
            services.MakeSettingsAvailableForUse(fetchNotificationsServiceBusSettings);
        }

        private static void RegisterSettingsForMatching(
            this IServiceCollection services,
            Func<IServiceProvider, MatchingConfigurationSettings> fetchMatchingConfigurationSettings,
            Func<IServiceProvider, ScoringCacheSettings> fetchScoringCacheSettings)
        {
            services.MakeSettingsAvailableForUse(fetchMatchingConfigurationSettings);
            services.MakeSettingsAvailableForUse(fetchScoringCacheSettings);
        }

        private static void RegisterSettingsForDataRefresh(
            this IServiceCollection services,
            Func<IServiceProvider, AzureAuthenticationSettings> fetchAzureAuthenticationSettings,
            Func<IServiceProvider, AzureDatabaseManagementSettings> fetchAzureDatabaseManagementSettings,
            Func<IServiceProvider, DataRefreshSettings> fetchDataRefreshSettings,
            Func<IServiceProvider, DonorGenotypePrecomputationSettings> fetchDonorGenotypePrecomputationSettings,
            Func<IServiceProvider, DonorGenotypePrecomputationSwitchSettings> fetchDonorGenotypePrecomputationSwitchSettings,
            Func<IServiceProvider, MessagingServiceBusSettings> fetchMessagingServiceBusSettings)
        {
            services.MakeSettingsAvailableForUse(fetchAzureAuthenticationSettings);
            services.MakeSettingsAvailableForUse(fetchAzureDatabaseManagementSettings);
            services.MakeSettingsAvailableForUse(fetchDataRefreshSettings);
            services.MakeSettingsAvailableForUse(fetchDonorGenotypePrecomputationSettings);
            services.MakeSettingsAvailableForUse(fetchDonorGenotypePrecomputationSwitchSettings);
            services.MakeSettingsAvailableForUse(fetchMessagingServiceBusSettings);
        }

        #endregion
    }
}