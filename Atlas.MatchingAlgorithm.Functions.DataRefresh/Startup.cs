using Atlas.Common.ApplicationInsights;
using Atlas.Common.Caching;
using Atlas.Common.Notifications;
using Atlas.HlaMetadataDictionary.ExternalInterface.Settings;
using Atlas.HlaMetadataDictionary.ExternalInterface.DependencyInjection;
using Atlas.MatchingAlgorithm.DependencyInjection;
using Atlas.MatchingAlgorithm.Settings;
using Atlas.MatchingAlgorithm.Settings.Azure;
using Atlas.MatchingAlgorithm.Settings.ServiceBus;
using GenotypeImputationSettings = Atlas.MatchPrediction.ExternalInterface.Settings.GenotypeImputationSettings;
using HaplotypeFrequencySetCacheSettings = Atlas.MatchPrediction.ExternalInterface.Settings.HaplotypeFrequencySetCacheSettings;
using Atlas.MultipleAlleleCodeDictionary.Settings;
using Azure.Core.Serialization;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System.Linq;
using static Atlas.Common.Utils.Extensions.DependencyInjectionUtils;

namespace Atlas.MatchingAlgorithm.Functions.DataRefresh
{
    internal static class Startup
    {
        /// <summary>
        /// The serializers of the app: Json.NET for the message bodies that its triggers bind, and for its HTTP results.
        /// The in-process tests (Atlas.MatchingAlgorithm.Test.DataRefresh) host the app with these too.
        /// </summary>
        public static void ConfigureSerialization(IServiceCollection services)
        {
            services.Configure<WorkerOptions>(options =>
            {
                var settings = NewtonsoftJsonObjectSerializer.CreateJsonSerializerSettings();
                settings.ContractResolver = new CamelCasePropertyNamesContractResolver();
                settings.NullValueHandling = NullValueHandling.Ignore;

                options.Serializer = new NewtonsoftJsonObjectSerializer();
            });

            // Workaround to set Json.NET json serializer. Registration above is also required to make Json.Net work in non-http triggered functions
            services.AddMvcCore().AddNewtonsoftJson(options =>
            {
                options.SerializerSettings.NullValueHandling = NullValueHandling.Ignore;
            });
        }

        /// <summary>
        /// Removes the rule that Application Insights adds to send only warnings and above, so that the app's own log filters
        /// decide what it sends. The in-process tests host the app with this too.
        /// </summary>
        public static void ConfigureLogging(ILoggingBuilder logging)
        {
            logging.Services.Configure<LoggerFilterOptions>(options =>
            {
                LoggerFilterRule defaultRule = options.Rules.FirstOrDefault(rule => rule.ProviderName
                    == "Microsoft.Extensions.Logging.ApplicationInsights.ApplicationInsightsLoggerProvider");
                if (defaultRule is not null)
                {
                    options.Rules.Remove(defaultRule);
                }
            });
        }

        public static void Configure(IServiceCollection services)
        {
            RegisterSettings(services);

            services.AddHealthChecks();

            services.RegisterDataRefresh(OptionsReaderFor<AzureAuthenticationSettings>(),
                OptionsReaderFor<AzureDatabaseManagementSettings>(),
                OptionsReaderFor<DataRefreshSettings>(),
                OptionsReaderFor<DonorGenotypePrecomputationSettings>(),
                OptionsReaderFor<DonorGenotypePrecomputationSwitchSettings>(),
                OptionsReaderFor<ApplicationInsightsSettings>(),
                OptionsReaderFor<AzureStorageSettings>(),
                OptionsReaderFor<HlaMetadataDictionarySettings>(),
                OptionsReaderFor<MacDictionarySettings>(),
                OptionsReaderFor<MessagingServiceBusSettings>(),
                OptionsReaderFor<NotificationsServiceBusSettings>(),
                OptionsReaderFor<DonorManagementSettings>(),
                ConnectionStringReader("PersistentSql"),
                ConnectionStringReader("SqlA"),
                ConnectionStringReader("SqlB"),
                ConnectionStringReader("DonorSql"));

            // This app holds a cached copy of the dictionary, so it needs to notice when the dictionary is
            // recreated - by itself or by anything else.
            services.RegisterHlaMetadataDictionaryCacheInvalidation();

            // The last stage applies the queued donor updates, and precomputes the genotypes of the donors that it writes, as the
            // donor management app does.
            services.RegisterDonorImportGenotypeSetPrecompute(
                OptionsReaderFor<ApplicationInsightsSettings>(),
                OptionsReaderFor<HlaMetadataDictionarySettings>(),
                OptionsReaderFor<MacDictionarySettings>(),
                OptionsReaderFor<GenotypeImputationSettings>(),
                OptionsReaderFor<DonorGenotypePrecomputationSwitchSettings>(),
                ConnectionStringReader("MatchPredictionSql"));

            // The genotype set compute debug endpoint. Here rather than in the matching algorithm app, so that its imputations
            // do not compete with searches.
            services.RegisterGenotypeSetDebug(
                OptionsReaderFor<ApplicationInsightsSettings>(),
                OptionsReaderFor<HlaMetadataDictionarySettings>(),
                OptionsReaderFor<MacDictionarySettings>(),
                OptionsReaderFor<GenotypeImputationSettings>(),
                OptionsReaderFor<DebugSettings>(),
                ConnectionStringReader("MatchPredictionSql"));

            services.RegisterDistributedCacheTypes(OptionsReaderFor<DistributedCacheSettings>());
        }

        private static void RegisterSettings(IServiceCollection services)
        {
            services.RegisterAsOptions<ApplicationInsightsSettings>("ApplicationInsights");
            services.RegisterAsOptions<AzureAuthenticationSettings>("AzureManagement:Authentication");
            services.RegisterAsOptions<AzureDatabaseManagementSettings>("AzureManagement:Database");
            services.RegisterAsOptions<AzureStorageSettings>("AzureStorage");
            services.RegisterAsOptions<DataRefreshSettings>("DataRefresh");
            services.RegisterAsOptions<DebugSettings>("Debug");
            services.RegisterAsOptions<DistributedCacheSettings>("DistributedCache");
            services.RegisterAsOptions<DonorGenotypePrecomputationSettings>("DataRefresh:Precompute");
            services.RegisterAsOptions<DonorGenotypePrecomputationSwitchSettings>("DonorGenotypePrecomputation");
            services.RegisterAsOptions<DonorManagementSettings>("DataRefresh:DonorManagement");
            services.RegisterAsOptions<GenotypeImputationSettings>("GenotypeImputation");
            services.RegisterAsValidatedOptions<HaplotypeFrequencySetCacheSettings>("HaplotypeFrequencySetCache");
            services.RegisterAsOptions<HlaMetadataDictionarySettings>("HlaMetadataDictionary");
            services.RegisterAsOptions<MacDictionarySettings>("MacDictionary");
            services.RegisterAsOptions<MessagingServiceBusSettings>("MessagingServiceBus");
            services.RegisterAsOptions<NotificationsServiceBusSettings>("NotificationsServiceBus");
        }
    }
}
