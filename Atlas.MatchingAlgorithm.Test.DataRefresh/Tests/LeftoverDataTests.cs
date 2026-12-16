using Atlas.MatchingAlgorithm.Data.Context;
using Atlas.MatchingAlgorithm.Data.Models.Entities;
using Atlas.MatchingAlgorithm.Test.DataRefresh.Infrastructure;
using AwesomeAssertions;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.DataRefresh.Tests;

/// <summary>
/// Guards the old rows of the happy path test against a new table of the transient database: without a row in it, that test
/// would not see that the refresh does not empty it. Needs no containers: the Atlas build runs this with the unit tests.
/// </summary>
[TestFixture]
internal class LeftoverDataTests
{
    /// <summary>A refresh keeps the names: their rows do not depend on the donors.</summary>
    private static readonly Type[] TablesThatARefreshKeeps = [typeof(HlaName), typeof(PGroupName)];

    [Test]
    public void Rows_HaveOneForEachTableThatARefreshEmpties()
    {
        // Only the model is read: nothing connects to this server.
        using var context = new ContextFactory().Create("Server=not-used");
        var tables = context.Model.GetEntityTypes().Select(entity => entity.ClrType);

        LeftoverData.Rows().Select(row => row.GetType()).Should().BeEquivalentTo(tables.Except(TablesThatARefreshKeeps));
    }
}
