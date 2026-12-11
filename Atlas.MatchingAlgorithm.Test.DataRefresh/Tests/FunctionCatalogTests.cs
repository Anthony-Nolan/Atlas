using Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using DataRefreshStartup = Atlas.MatchingAlgorithm.Functions.DataRefresh.Startup;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Tests;

/// <summary>
/// Guards the trigger adapter against drift from the app: every function of the Data Refresh app must be one the adapter
/// can run, with its bindings resolved from the app's settings. A new function, or a trigger of a new kind, fails here
/// before it is missed silently in the in-process tests. Needs no containers: the Atlas build runs these with the unit
/// tests.
/// </summary>
[TestFixture]
internal class FunctionCatalogTests
{
    private IReadOnlyList<FunctionDefinition> functions;

    [OneTimeSetUp]
    public void ReadCatalog()
    {
        var template = JObject.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Apps/DataRefresh/local.settings.template.json")));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(((JObject)template["Values"])!.Properties()
                .Select(property => new KeyValuePair<string, string>(property.Name, property.Value.ToString())))
            .Build();

        functions = FunctionCatalog.Read(typeof(DataRefreshStartup).Assembly, configuration, ReadHostJson());
    }

    [Test]
    public void EveryFunction_IsOneTheAdapterCanRun()
    {
        functions.OfType<UnsupportedFunction>().Should().BeEmpty();
    }

    /// <summary>
    /// The functions the in-process tests rely on. A function that is renamed or removed must be looked at here, and in
    /// the tests that call it.
    /// </summary>
    [Test]
    public void Catalog_HasTheFunctionsOfTheDataRefresh()
    {
        functions.Select(f => (f.Name, Kind: f.GetType().Name)).Should().Contain(
        [
            ("SubmitDataRefreshRequestManual", nameof(HttpFunction)),
            ("RunDataRefreshCleanup", nameof(HttpFunction)),
            ("ResolvePausedDataRefresh", nameof(HttpFunction)),
            ("SubmitDataRefreshRequest", nameof(TimerFunction)),
            ("RecoverStalledDataRefreshes", nameof(TimerFunction)),
            ("FinaliseCompletedPrecomputationRuns", nameof(TimerFunction)),
            ("MarkAbandonedPrecomputationBatches", nameof(TimerFunction)),
            ("RequeueFailedPrecomputationBatches", nameof(TimerFunction)),
            ("RunDataRefresh", nameof(ServiceBusFunction)),
            ("RunDataRefreshCleanupAfterJobRequestDeadLetters", nameof(ServiceBusFunction)),
            ("AbandonDeadLetteredPrecomputationBatches", nameof(ServiceBusFunction)),
        ]);
    }

    [Test]
    public void DeadLetterTriggers_ReadTheDeadLetterQueueOfTheSubscription()
    {
        var deadLetterTriggers = functions.OfType<ServiceBusFunction>().Where(f => f.DeadLetterQueue).ToList();

        deadLetterTriggers.Select(f => (f.Name, f.Topic, f.Subscription)).Should().BeEquivalentTo(
        [
            ("RunDataRefreshCleanupAfterJobRequestDeadLetters", "data-refresh-requests", "data-refresh"),
            ("AbandonDeadLetteredPrecomputationBatches", "donor-genotype-precomputation-requests", "precomputation-worker"),
        ]);
    }

    [Test]
    public void HostJson_GivesTheLockRenewalOfTheLongRunningRefresh()
    {
        ReadHostJson().MaxAutoLockRenewalDuration.Should().BeGreaterThan(TimeSpan.FromDays(2));
    }

    /// <summary>
    /// No trigger of the app sets AutoCompleteMessages, so host.json decides, and the Functions host completes their
    /// messages. The property of the attribute is false for all of them: the adapter must not read it alone.
    /// </summary>
    [Test]
    public void ServiceBusTriggers_CompleteTheirMessages_AsHostJsonSays()
    {
        ReadHostJson().AutoCompleteMessages.Should().BeTrue();
        functions.OfType<ServiceBusFunction>().Should().HaveCount(3);
    }

    private static HostJson ReadHostJson() => HostJson.Read(Path.Combine(AppContext.BaseDirectory, "Apps/DataRefresh/host.json"));
}
