using Atlas.Common.ServiceBus.Monitoring;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System;

namespace Atlas.Common.ServiceBus.DependencyInjection
{
    public static class ServiceCollectionExtension
    {
        public static void RegisterServiceBusServices(this IServiceCollection services, Func<IServiceProvider, string> connectionStringAccessor)
        {
            services.TryAddSingleton(isp => new ServiceBusClient(connectionStringAccessor(isp)));
            services.TryAddSingleton<IMessageReceiverFactory, MessageReceiverFactory>();
            services.TryAddSingleton<ITopicClientFactory, TopicClientFactory>();
        }

        public static void RegisterServiceBusAsKeyedServices(this IServiceCollection services, object key, Func<IServiceProvider, string> connectionStringAccessor)
        {
            services.TryAddKeyedSingleton(key, (isp, _) => new ServiceBusClient(connectionStringAccessor(isp)));
            services.TryAddKeyedSingleton<IMessageReceiverFactory>(key, (isp, key) => new MessageReceiverFactory(isp.GetRequiredKeyedService<ServiceBusClient>(key)));
            services.TryAddKeyedSingleton<ITopicClientFactory>(key, (isp, key) => new TopicClientFactory(isp.GetRequiredKeyedService<ServiceBusClient>(key)));
        }

        /// <summary>
        /// Registers a <see cref="IServiceBusSubscriptionReader"/>. It reads the counts through Azure Resource Manager,
        /// which needs the Reader role on the namespace. It peeks with a client of its own, which needs the Listen right.
        /// </summary>
        public static void RegisterServiceBusSubscriptionReader(
            this IServiceCollection services,
            Func<IServiceProvider, ServiceBusSubscriptionReaderSettings> settingsAccessor)
        {
            services.TryAddSingleton<IServiceBusSubscriptionReader>(isp => new ServiceBusSubscriptionReader(settingsAccessor(isp)));
        }
    }
}
