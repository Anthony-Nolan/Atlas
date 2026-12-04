using System;
using System.IO;
using System.Text.Json;
using Atlas.Common.ApplicationInsights;
using AwesomeAssertions;
using NUnit.Framework;

namespace Atlas.Common.Test.ApplicationInsights;

[TestFixture]
public class AtlasVersionTests
{
    [Test]
    public void Value_IsTheVersionInVersionJson()
    {
        using var versionJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "version.json")));
        var expectedVersion = versionJson.RootElement.GetProperty("version").GetString();

        AtlasVersion.Value.Should().Be(expectedVersion);
    }

    /// <summary>The folder that holds <c>Atlas.slnx</c> and <c>version.json</c>.</summary>
    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "Atlas.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Could not find the repository root (Atlas.slnx).");
    }
}
