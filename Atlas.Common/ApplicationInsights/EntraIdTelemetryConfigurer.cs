using Azure.Identity;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.Extensions.Options;

namespace Atlas.Common.ApplicationInsights
{
    /// <summary>
    /// Sends the telemetry with Microsoft Entra ID as the managed identity in
    /// <see cref="ApplicationInsightsSettings.ManagedIdentityClientId"/>, if set. For hosts that are not Functions hosts
    /// (e.g. Container Apps), which ignore the <c>APPLICATIONINSIGHTS_AUTHENTICATION_STRING</c> app setting.
    /// </summary>
    public class EntraIdTelemetryConfigurer : IConfigureOptions<TelemetryConfiguration>
    {
        private readonly string managedIdentityClientId;

        public EntraIdTelemetryConfigurer(ApplicationInsightsSettings settings)
        {
            managedIdentityClientId = settings.ManagedIdentityClientId;
        }

        public void Configure(TelemetryConfiguration configuration)
        {
            if (!UsesEntraId)
            {
                return;
            }

            configuration.SetAzureTokenCredential(new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(managedIdentityClientId)));
        }

        public bool UsesEntraId => !string.IsNullOrWhiteSpace(managedIdentityClientId);
    }
}
