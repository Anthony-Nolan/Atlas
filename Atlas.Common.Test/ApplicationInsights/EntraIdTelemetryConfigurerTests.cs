using System.Linq;
using Atlas.Common.ApplicationInsights;
using AwesomeAssertions;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NUnit.Framework;

namespace Atlas.Common.Test.ApplicationInsights
{
    [TestFixture]
    public class EntraIdTelemetryConfigurerTests
    {
        private const string ClientId = "00000000-0000-0000-0000-000000000001";

        [Test]
        public void UsesEntraId_WhenClientIdConfigured_IsTrue()
        {
            new EntraIdTelemetryConfigurer(new ApplicationInsightsSettings { ManagedIdentityClientId = ClientId })
                .UsesEntraId.Should().BeTrue();
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void UsesEntraId_WhenClientIdNotConfigured_IsFalse(string clientId)
        {
            new EntraIdTelemetryConfigurer(new ApplicationInsightsSettings { ManagedIdentityClientId = clientId })
                .UsesEntraId.Should().BeFalse();
        }

        [TestCase(ClientId)]
        [TestCase(null)]
        public void RegisterAtlasLogger_ResolvesTelemetryConfiguration_WithOrWithoutClientId(string clientId)
        {
            using var provider = ServicesWith(new ApplicationInsightsSettings { ManagedIdentityClientId = clientId }).BuildServiceProvider();

            provider.GetRequiredService<TelemetryConfiguration>().Should().NotBeNull();
        }

        [Test]
        public void RegisterAtlasLogger_WhenCalledMoreThanOnce_RegistersConfigurerOnce()
        {
            var services = ServicesWith(new ApplicationInsightsSettings());
            services.RegisterAtlasLogger(_ => new ApplicationInsightsSettings());

            services.Count(d => d.ServiceType == typeof(IConfigureOptions<TelemetryConfiguration>)
                                && d.ImplementationType == typeof(EntraIdTelemetryConfigurer))
                .Should().Be(1);
        }

        private static IServiceCollection ServicesWith(ApplicationInsightsSettings settings)
        {
            var services = new ServiceCollection();
            services.RegisterAtlasLogger(_ => settings);
            return services;
        }
    }
}
