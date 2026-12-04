using Atlas.Common.ApplicationInsights;
using AutoFixture;
using AwesomeAssertions;
using Microsoft.ApplicationInsights.DataContracts;
using NUnit.Framework;

namespace Atlas.Common.Test.ApplicationInsights;

[TestFixture]
public class AtlasVersionTelemetryInitializerTests
{
    private Fixture fixture;

    [SetUp]
    public void SetUp()
    {
        fixture = new Fixture();
    }

    [Test]
    public void Initialize_SetsComponentVersionToTheVersion()
    {
        var version = fixture.Create<string>();
        var telemetry = new TraceTelemetry(fixture.Create<string>());

        new AtlasVersionTelemetryInitializer(version).Initialize(telemetry);

        telemetry.Context.Component.Version.Should().Be(version);
    }

    [Test]
    public void Initialize_WhenTelemetryAlreadyHasAVersion_OverwritesIt()
    {
        var version = fixture.Create<string>();
        var telemetry = new DependencyTelemetry { Context = { Component = { Version = fixture.Create<string>() } } };

        new AtlasVersionTelemetryInitializer(version).Initialize(telemetry);

        telemetry.Context.Component.Version.Should().Be(version);
    }

    [Test]
    public void Initialize_WithTheDefaultConstructor_SetsTheAtlasVersion()
    {
        var telemetry = new TraceTelemetry(fixture.Create<string>());

        new AtlasVersionTelemetryInitializer().Initialize(telemetry);

        telemetry.Context.Component.Version.Should().Be(AtlasVersion.Value);
    }
}
