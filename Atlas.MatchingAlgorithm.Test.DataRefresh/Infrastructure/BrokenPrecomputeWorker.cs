using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Public.Models.MatchPrediction;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Services.DataRefresh.Precompute;
using Atlas.MatchPrediction.ExternalInterface.Models.HaplotypeFrequencySet;
using Atlas.MatchPrediction.Models;
using Atlas.MatchPrediction.Services.HaplotypeFrequencies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using HfSetHaplotypeNames = Atlas.Common.Public.Models.GeneticData.PhenotypeInfo.LociInfo<string>;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;

/// <summary>
/// The services of a precompute worker that is broken as in the manual case TC-101, and fails a known number of batches.
/// <list type="bullet">
/// <item>It cannot read the frequency sets: each lookup times out, as when the match prediction database does not
/// answer. So each batch it takes fails, through the worker's own handling of a temporary error.</item>
/// <item>After <c>failedBatchCount</c> failed batches it fails no more: it holds the next message, without claiming its
/// batch, until its host stops, and then the worker abandons the message, so the next worker gets it.</item>
/// </list>
/// So the count of failed batches does not depend on how fast the worker fails, nor on when the test restarts it.
/// </summary>
internal static class BrokenPrecomputeWorker
{
    public static Action<IServiceCollection> Services(int failedBatchCount) => services =>
    {
        var failedBatches = new FailedBatchCounter(failedBatchCount);

        // After the worker's registrations: the last registration wins.
        services.AddScoped<IHaplotypeFrequencyLookupService, TimingOutFrequencySetLookup>();
        services.Decorate<IDonorGenotypePrecomputationBatchProcessor>((processor, provider) =>
            new StopAfterFailedBatches(processor, failedBatches, provider.GetRequiredService<IHostApplicationLifetime>()));
    };

    private sealed class FailedBatchCounter(int limit)
    {
        private int count;

        public bool IsReached => Volatile.Read(ref count) >= limit;

        public void Add() => Interlocked.Increment(ref count);
    }

    private sealed class StopAfterFailedBatches(
        IDonorGenotypePrecomputationBatchProcessor processor,
        FailedBatchCounter failedBatches,
        IHostApplicationLifetime lifetime) : IDonorGenotypePrecomputationBatchProcessor
    {
        public async Task<DonorGenotypePrecomputationBatchResult> ProcessBatch(
            DonorGenotypePrecomputationBatchRequest request,
            TransientDatabase database,
            bool isRedelivery)
        {
            if (failedBatches.IsReached)
            {
                // Throws when the host stops: the worker abandons the message, and Service Bus delivers it again.
                await Task.Delay(Timeout.Infinite, lifetime.ApplicationStopping);
            }

            var result = await processor.ProcessBatch(request, database, isRedelivery);
            if (result == DonorGenotypePrecomputationBatchResult.Failed)
            {
                failedBatches.Add();
            }

            return result;
        }
    }

    private sealed class TimingOutFrequencySetLookup : IHaplotypeFrequencyLookupService
    {
        public Task<HaplotypeFrequencySetResponse> GetHaplotypeFrequencySets(FrequencySetMetadata donorInfo, FrequencySetMetadata patientInfo) =>
            throw TimedOut();

        public Task<HaplotypeFrequencySet> GetSingleHaplotypeFrequencySet(FrequencySetMetadata setMetaData) => throw TimedOut();

        public Task<FrequencySetCacheEntry> GetAllHaplotypeFrequencies(int setId) => throw TimedOut();

        public Task<decimal> GetFrequencyForHla(int setId, HfSetHaplotypeNames hla, ISet<Locus> excludedLoci) => throw TimedOut();

        public Task<decimal[]> GetFrequenciesForHla(int setId, IReadOnlyList<HfSetHaplotypeNames> hlas, ISet<Locus> excludedLoci) =>
            throw TimedOut();

        private static TimeoutException TimedOut() =>
            new("The match prediction database did not answer (the broken worker of the in-process tests).");
    }
}

internal static class ServiceCollectionDecoration
{
    /// <summary>Wraps the last registration of <typeparamref name="TService"/>, with its lifetime.</summary>
    public static void Decorate<TService>(this IServiceCollection services, Func<TService, IServiceProvider, TService> decorate)
        where TService : class
    {
        var registration = services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(TService))
                           ?? throw new InvalidOperationException($"{typeof(TService).Name} is not registered.");
        services.Remove(registration);

        services.Add(new ServiceDescriptor(
            typeof(TService),
            provider => decorate(Create<TService>(registration, provider), provider),
            registration.Lifetime));
    }

    private static TService Create<TService>(ServiceDescriptor registration, IServiceProvider provider) =>
        (TService)(registration.ImplementationInstance
                   ?? registration.ImplementationFactory?.Invoke(provider)
                   ?? ActivatorUtilities.CreateInstance(provider, registration.ImplementationType!));
}
