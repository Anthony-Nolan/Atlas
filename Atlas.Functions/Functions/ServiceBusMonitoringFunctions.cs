using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Atlas.Common.Utils;
using Atlas.Functions.Services.ServiceBusMonitoring;
using Microsoft.Azure.Functions.Worker;

namespace Atlas.Functions.Functions
{
    internal class ServiceBusMonitoringFunctions
    {
        private readonly IServiceBusSubscriptionProbe probe;

        public ServiceBusMonitoringFunctions(IServiceBusSubscriptionProbe probe)
        {
            this.probe = probe;
        }

        /// <summary>
        /// Records the message counts of each Service Bus topic subscription as Application Insights metrics. Azure Monitor
        /// only splits the Service Bus metrics by topic (ATL-594).
        /// </summary>
        [SuppressMessage(null, SuppressMessage.UnusedParameter, Justification = SuppressMessage.UsedByAzureTrigger)]
        [Function(nameof(RecordServiceBusSubscriptionMetrics))]
        public async Task RecordServiceBusSubscriptionMetrics(
            [TimerTrigger("%ServiceBusMonitoring:CronSchedule%")] TimerInfo timer)
        {
            await probe.RecordSubscriptionMetrics();
        }
    }
}
