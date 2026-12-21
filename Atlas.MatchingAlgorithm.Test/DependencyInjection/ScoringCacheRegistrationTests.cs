using System.Linq;
using Atlas.Common.Caching;
using Atlas.MatchingAlgorithm.DependencyInjection;
using Atlas.MatchingAlgorithm.Services.ConfigurationProviders;
using Atlas.MatchingAlgorithm.Services.Search.Scoring;
using Atlas.MatchingAlgorithm.Settings;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.DependencyInjection;

/// <summary>
/// Both places that register <see cref="IScoringCache"/> make its cache provider a singleton, so that the scoring results
/// live for the whole process, and register the provider as the one <see cref="IHlaVersionedCache"/>, so that the HLA
/// Metadata Dictionary cache invalidation clears it.
/// </summary>
[TestFixture]
public class ScoringCacheRegistrationTests
{
    private Fixture fixture;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
    }

    [Test]
    public void RegisterSearch_RegistersTheProviderAsASingletonAndTheCacheAsScoped()
    {
        var settings = new ScoringCacheSettings { MaximumEntries = fixture.Create<int>() };
        var services = new ServiceCollection();
        services.RegisterSearch(_ => null, _ => null, _ => null, _ => null, _ => null, _ => null, _ => null, _ => null,
            _ => settings, _ => null, _ => null, _ => null, _ => null);

        ShouldRegisterTheProviderOnce(services);
    }

    [Test]
    public void RegisterSearch_TakesTheEntryLimitFromTheSetting()
    {
        var settings = new ScoringCacheSettings { MaximumEntries = fixture.Create<int>() };
        var services = new ServiceCollection();
        services.RegisterSearch(_ => null, _ => null, _ => null, _ => null, _ => null, _ => null, _ => null, _ => null,
            _ => settings, _ => null, _ => null, _ => null, _ => null);
        using var provider = services.BuildServiceProvider();
        var cacheProvider = (ScoringCacheProvider)provider.GetRequiredService<IScoringCacheProvider>();

        foreach (var key in fixture.CreateMany<string>(settings.MaximumEntries))
        {
            cacheProvider.Cache.GetOrAdd(key, _ => key, new MemoryCacheEntryOptions { Size = 1 });
        }
        cacheProvider.Count.Should().Be(settings.MaximumEntries);

        cacheProvider.Cache.GetOrAdd(fixture.Create<string>(), _ => fixture.Create<string>(), new MemoryCacheEntryOptions { Size = 1 });
        cacheProvider.Count.Should().BeLessThanOrEqualTo(settings.MaximumEntries);
    }

    [Test]
    public void RegisterSearch_CalledTwice_RegistersTheVersionedCacheOnce()
    {
        var settings = new ScoringCacheSettings { MaximumEntries = fixture.Create<int>() };
        var services = new ServiceCollection();
        for (var i = 0; i < 2; i++)
        {
            services.RegisterSearch(_ => null, _ => null, _ => null, _ => null, _ => null, _ => null, _ => null, _ => null,
                _ => settings, _ => null, _ => null, _ => null, _ => null);
        }

        ShouldRegisterTheProviderOnce(services);
    }

    [Test]
    public void RegisterMatchingAlgorithmScoring_RegistersTheProviderAsASingletonAndTheCacheAsScoped()
    {
        var services = new ServiceCollection();
        services.RegisterMatchingAlgorithmScoring(_ => null, _ => null, _ => null, _ => null);

        ShouldRegisterTheProviderOnce(services);
    }

    [Test]
    public void RegisterMatchingAlgorithmScoring_CalledTwice_RegistersTheVersionedCacheOnce()
    {
        var services = new ServiceCollection();
        for (var i = 0; i < 2; i++)
        {
            services.RegisterMatchingAlgorithmScoring(_ => null, _ => null, _ => null, _ => null);
        }

        ShouldRegisterTheProviderOnce(services);
    }

    private static void ShouldRegisterTheProviderOnce(IServiceCollection services)
    {
        services.Where(d => d.ServiceType == typeof(IScoringCacheProvider))
            .Should().ContainSingle().Which.Lifetime.Should().Be(ServiceLifetime.Singleton);
        services.Where(d => d.ServiceType == typeof(IHlaVersionedCache))
            .Should().ContainSingle().Which.Lifetime.Should().Be(ServiceLifetime.Singleton);
        services.Where(d => d.ServiceType == typeof(IScoringCache))
            .Should().AllSatisfy(d => d.Lifetime.Should().Be(ServiceLifetime.Scoped));

        // The scoring cache reads the active version, which needs SQL, so the provider gets one that does not.
        services.Replace(ServiceDescriptor.Scoped(_ => Substitute.For<IActiveHlaNomenclatureVersionAccessor>()));

        // A singleton must not take a scoped service: ValidateScopes would throw here if it did.
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var cacheProvider = provider.GetRequiredService<IScoringCacheProvider>();
        provider.GetServices<IHlaVersionedCache>().Should().ContainSingle().Which.Should().BeSameAs(cacheProvider);

        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IScoringCache>().Should().BeOfType<ScoringCache>();
    }
}
