using System.Linq;
using System.Reflection;

namespace Atlas.Common.ApplicationInsights;

internal static class AtlasVersion
{
    /// <summary>
    /// The Atlas version that the build reads from <c>version.json</c>, for example <c>4.2.0</c>.
    /// </summary>
    public static string Value { get; } = typeof(AtlasVersion).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "AtlasVersion")
        .Value;
}
