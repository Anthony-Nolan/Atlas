using System;
using Atlas.Common.ApplicationInsights;
using Atlas.Common.Caching;
using Atlas.Common.Utils.Extensions;
using Atlas.MultipleAlleleCodeDictionary.ApplicationInsights;
using Atlas.MultipleAlleleCodeDictionary.AzureStorage.Repositories;
using Atlas.MultipleAlleleCodeDictionary.Services;
using Atlas.MultipleAlleleCodeDictionary.Services.MacImport;
using Atlas.MultipleAlleleCodeDictionary.Settings;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atlas.MultipleAlleleCodeDictionary.ExternalInterface.DependencyInjection
{
    public static class ServiceConfiguration
    {
        public static void RegisterMacDictionary(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings
        )
        {
            services.RegisterMacDictionarySettings(fetchApplicationInsightsSettings, fetchMacDictionarySettings);
            services.RegisterMacDictionaryServices();
            services.RegisterAtlasLogger(fetchApplicationInsightsSettings);
            services.RegisterLifeTimeScopedCacheTypes();
        }

        public static void RegisterMacImport(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings,
            Func<IServiceProvider, MacDownloadSettings> fetchMacDownloadSettings
        )
        {
            services.RegisterMacImportSettings(fetchApplicationInsightsSettings, fetchMacDictionarySettings, fetchMacDownloadSettings);
            services.RegisterMacImportServices();
            services.RegisterAtlasLogger(fetchApplicationInsightsSettings);
            services.RegisterLifeTimeScopedCacheTypes();
        }

        internal static void RegisterMacFetcher(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, MacDownloadSettings> fetchMacDownloadSettings
        )
        {
            services.RegisterMacDownloadSettings(fetchApplicationInsightsSettings, fetchMacDownloadSettings);
            services.RegisterMacFetcherServices();
            services.RegisterAtlasLogger(fetchApplicationInsightsSettings);
        }

        private static void RegisterMacDictionarySettings(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings)
        {
            services.MakeSettingsAvailableForUse(fetchApplicationInsightsSettings);
            services.MakeSettingsAvailableForUse(fetchMacDictionarySettings);
        }

        private static void RegisterMacImportSettings(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, MacDictionarySettings> fetchMacDictionarySettings,
            Func<IServiceProvider, MacDownloadSettings> fetchMacDownloadSettings)
        {
            services.RegisterMacDownloadSettings(fetchApplicationInsightsSettings, fetchMacDownloadSettings);
            services.MakeSettingsAvailableForUse(fetchMacDictionarySettings);
        }

        private static void RegisterMacDownloadSettings(
            this IServiceCollection services,
            Func<IServiceProvider, ApplicationInsightsSettings> fetchApplicationInsightsSettings,
            Func<IServiceProvider, MacDownloadSettings> fetchMacDownloadSettings)
        {
            services.MakeSettingsAvailableForUse(fetchApplicationInsightsSettings);
            services.MakeSettingsAvailableForUse(fetchMacDownloadSettings);
        }

        private static void RegisterMacDictionaryServices(this IServiceCollection services)
        {
            services.RegisterSharedServices();

            // Deliberately a singleton, rather than an entry per MAC in the shared expiring cache: MAC data is append-only,
            // so it wants one process-wide lookup table with no expiry. See MacStore.
            services.TryAddSingleton<IMacStore, MacStore>();
            services.AddScoped<IMacCacheService, MacCacheService>();
            services.AddScoped<IMacDictionary, MacDictionary>();
            services.AddScoped<IMacExpander, MacExpander>();
        }

        private static void RegisterMacImportServices(this IServiceCollection services)
        {
            services.RegisterSharedServices();

            services.RegisterMacFetcherServices();
            services.AddScoped<IMacImporter, MacImporter>();
            services.AddScoped<IMacImportEvents, MacImportEvents>();
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddEnumerable(ServiceDescriptor.Singleton<ITelemetryInitializer, MacImportEventsTelemetryInitializer>());
        }

        private static void RegisterMacFetcherServices(this IServiceCollection services)
        {
            services.AddScoped<IMacFetcher, MacFetcher>();
            services.AddScoped<IMacParser, MacLineParser>();
            services.AddHttpClient(MacCodeDownloader.HttpClientName, client => client.Timeout = MacCodeDownloader.DownloadTimeout);
            services.AddScoped<IMacCodeDownloader, MacCodeDownloader>();
        }

        private static void RegisterSharedServices(this IServiceCollection services)
        {
            // A singleton, so the MAC table client is built and the table checked once per process, not once per scope.
            services.TryAddSingleton<IMacTableClientProvider, MacTableClientProvider>();
            services.AddScoped<IMacRepository, MacRepository>();
        }
    }
}