using System;
using System.Linq;
using Atlas.MatchingAlgorithm.Data.Persistent.Repositories;
using Atlas.MatchingAlgorithm.DependencyInjection;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.DependencyInjection;

/// <summary>
/// ATL-198: both places that register <see cref="IScoringWeightingRepository"/> make it a singleton, so the weightings
/// are read once per process, with the scoped <see cref="IScoringWeightingReader"/> that it reads them through.
/// </summary>
[TestFixture]
public class ScoringWeightingRegistrationTests
{
    [Test]
    public void RegisterSearch_RegistersTheRepositoryAsASingletonAndTheReaderAsScoped()
    {
        var services = new ServiceCollection();
        services.RegisterSearch(_ => null, _ => null, _ => null, _ => null, _ => null, _ => null, _ => null, _ => null,
            _ => null, _ => null, _ => null, _ => null);

        ShouldRegisterBoth(services);
    }

    [Test]
    public void RegisterMatchingAlgorithmScoring_RegistersTheRepositoryAsASingletonAndTheReaderAsScoped()
    {
        var services = new ServiceCollection();
        services.RegisterMatchingAlgorithmScoring(_ => null, _ => null, _ => null, _ => null);

        ShouldRegisterBoth(services);
    }

    private static void ShouldRegisterBoth(IServiceCollection services)
    {
        ShouldBeRegistered(services, typeof(IScoringWeightingRepository), typeof(ScoringWeightingRepository), ServiceLifetime.Singleton);
        ShouldBeRegistered(services, typeof(IScoringWeightingReader), typeof(ScoringWeightingReader), ServiceLifetime.Scoped);

        // A singleton must not take a scoped service: ValidateScopes would throw here if it did.
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        provider.GetRequiredService<IScoringWeightingRepository>().Should().BeOfType<ScoringWeightingRepository>();
    }

    private static void ShouldBeRegistered(IServiceCollection services, Type serviceType, Type implementationType, ServiceLifetime lifetime)
    {
        var descriptor = services.Single(d => d.ServiceType == serviceType);
        descriptor.ImplementationType.Should().Be(implementationType);
        descriptor.Lifetime.Should().Be(lifetime);
    }
}
