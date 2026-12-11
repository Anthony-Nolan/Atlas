using Newtonsoft.Json.Linq;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;

/// <summary>
/// The Service Bus options of a function app, read from its host.json as the Functions host reads them. A value that
/// host.json leaves out has the default of the Service Bus extension (v5). <see cref="AutoCompleteMessages"/> applies to
/// the triggers that do not set it themselves.
/// </summary>
internal sealed record HostJson(TimeSpan MaxAutoLockRenewalDuration, int MaxConcurrentCalls, int PrefetchCount, bool AutoCompleteMessages)
{
    // The defaults of Microsoft.Azure.WebJobs.Extensions.ServiceBus v5, which the isolated worker's extension runs on.
    private static readonly TimeSpan DefaultMaxAutoLockRenewalDuration = TimeSpan.FromMinutes(5);
    private const int DefaultConcurrentCallsPerProcessor = 16;
    private const int DefaultPrefetchCount = 0;
    private const bool DefaultAutoCompleteMessages = true;

    public static HostJson Read(string path)
    {
        var serviceBus = JObject.Parse(File.ReadAllText(path)).SelectToken("extensions.serviceBus") as JObject ?? new JObject();

        return new HostJson(
            serviceBus.Value<string>("maxAutoLockRenewalDuration") is { } renewal ? TimeSpan.Parse(renewal) : DefaultMaxAutoLockRenewalDuration,
            serviceBus.Value<int?>("maxConcurrentCalls") ?? DefaultConcurrentCallsPerProcessor * Environment.ProcessorCount,
            serviceBus.Value<int?>("prefetchCount") ?? DefaultPrefetchCount,
            serviceBus.Value<bool?>("autoCompleteMessages") ?? DefaultAutoCompleteMessages);
    }
}
