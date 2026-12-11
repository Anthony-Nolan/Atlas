using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Hosting;

/// <summary>
/// Writes the telemetry of a host to a file instead of sending it to Application Insights: the traces, events and
/// exceptions that support would read there. A test attaches the file to its result.
/// </summary>
internal sealed class TelemetryFileChannel : ITelemetryChannel
{
    /// <summary>
    /// A connection string that names no real resource: the SDK collects telemetry only with one, and this channel,
    /// not the endpoint, receives it.
    /// </summary>
    public static readonly string ConnectionString = $"InstrumentationKey={Guid.Empty};IngestionEndpoint=http://localhost/";

    private readonly object writeLock = new();
    private readonly string hostName;

    public TelemetryFileChannel(string path, string hostName)
    {
        Path = path;
        this.hostName = hostName;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
    }

    public string Path { get; }

    public bool? DeveloperMode { get; set; }
    public string EndpointAddress { get; set; }

    public void Send(ITelemetry item)
    {
        var line = item switch
        {
            TraceTelemetry trace => $"{trace.SeverityLevel} {trace.Message}",
            EventTelemetry @event => $"Event {@event.Name} {string.Join(", ", @event.Properties.Select(p => $"{p.Key}={p.Value}"))}",
            ExceptionTelemetry exception => $"Exception {exception.Message}{Environment.NewLine}{exception.Exception}",
            _ => null,
        };

        if (line == null)
        {
            return;
        }

        lock (writeLock)
        {
            File.AppendAllText(Path, $"{item.Timestamp:HH:mm:ss.fff} [{hostName}] {line}{Environment.NewLine}");
        }
    }

    public void Flush()
    {
    }

    public void Dispose()
    {
    }
}
