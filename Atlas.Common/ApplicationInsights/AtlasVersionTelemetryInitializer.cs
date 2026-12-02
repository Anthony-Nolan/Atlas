using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.Extensibility;

namespace Atlas.Common.ApplicationInsights;

/// <summary>
/// Sets the application version (<c>application_Version</c> in Application Insights) of all telemetry items to the Atlas version.
///
/// It overwrites the version that the item already has: the SDK first sets the version of the entry assembly, which is
/// <c>1.0.0.0</c> for most apps. Telemetry items that the Functions host sends do not pass through this initializer.
/// </summary>
internal class AtlasVersionTelemetryInitializer : ITelemetryInitializer
{
    private readonly string version;

    public AtlasVersionTelemetryInitializer() : this(AtlasVersion.Value)
    {
    }

    internal AtlasVersionTelemetryInitializer(string version)
    {
        this.version = version;
    }

    public void Initialize(ITelemetry telemetry)
    {
        telemetry.Context.Component.Version = version;
    }
}
