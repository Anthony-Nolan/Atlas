using System;
using System.Threading;
using System.Threading.Tasks;
using Atlas.Common.Test.SharedTestHelpers.Builders;
using Atlas.MatchingAlgorithm.Data.Persistent.Models;
using Atlas.MatchingAlgorithm.Test.TestHelpers.Builders.DataRefresh;
using AutoFixture;
using AwesomeAssertions;
using EnumStringValues;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;

namespace Atlas.MatchingAlgorithm.Test.Services.DataRefresh.Runner;

[TestFixture]
public partial class DataRefreshRunnerTests
{
    // These tests are extensions of the Test setup defined in DataRefreshRunnerTests_Core: the stage events.

    [Test]
    public async Task RefreshData_FromScratch_SendsStartedAndCompletedEventForEveryStage()
    {
        var record = GivenARecord();

        await dataRefreshRunner.RefreshData(record.Id);

        foreach (var stage in EnumExtensions.EnumerateValues<DataRefreshStage>())
        {
            dataRefreshEvents.Received(1).StageStarted(record.Id, stage, DataRefreshStageExecutionMode.FromScratch);
            dataRefreshEvents.Received(1).StageCompleted(record.Id, stage, DataRefreshStageExecutionMode.FromScratch, Arg.Any<TimeSpan>());
        }
    }

    [Test]
    public async Task RefreshData_WhenStagesAreComplete_SendsNoEventsForSkippedStages()
    {
        var record = DataRefreshRecordBuilder.New
            .With(r => r.Id, fixture.Create<int>())
            .WithStagesCompletedUpToAndIncluding(DataRefreshStage.DonorImport)
            .Build();
        dataRefreshHistoryRepository.GetRecord(default).ReturnsForAnyArgs(record);

        await dataRefreshRunner.RefreshData(record.Id);

        foreach (var skippedStage in new[]
                 {
                     DataRefreshStage.MetadataDictionaryRefresh,
                     DataRefreshStage.IndexRemoval,
                     DataRefreshStage.DataDeletion,
                     DataRefreshStage.DonorImport
                 })
        {
            dataRefreshEvents.DidNotReceive().StageStarted(Arg.Any<int>(), skippedStage, Arg.Any<DataRefreshStageExecutionMode>());
            dataRefreshEvents.DidNotReceive()
                .StageCompleted(Arg.Any<int>(), skippedStage, Arg.Any<DataRefreshStageExecutionMode>(), Arg.Any<TimeSpan>());
        }

        dataRefreshEvents.Received(1).StageStarted(record.Id, DataRefreshStage.DonorHlaProcessing, DataRefreshStageExecutionMode.Continuation);
        dataRefreshEvents.Received(1).StageCompleted(
            record.Id, DataRefreshStage.DonorHlaProcessing, DataRefreshStageExecutionMode.Continuation, Arg.Any<TimeSpan>());
    }

    [Test]
    public async Task RefreshData_WhenMetadataDictionaryRefreshIsComplete_SendsNoEventsForIt()
    {
        var record = DataRefreshRecordBuilder.New
            .With(r => r.Id, fixture.Create<int>())
            .WithStageCompleted(DataRefreshStage.MetadataDictionaryRefresh)
            .Build();
        dataRefreshHistoryRepository.GetRecord(default).ReturnsForAnyArgs(record);

        await dataRefreshRunner.RefreshData(record.Id);

        dataRefreshEvents.DidNotReceive()
            .StageStarted(Arg.Any<int>(), DataRefreshStage.MetadataDictionaryRefresh, Arg.Any<DataRefreshStageExecutionMode>());
        dataRefreshEvents.DidNotReceive().StageCompleted(
            Arg.Any<int>(), DataRefreshStage.MetadataDictionaryRefresh, Arg.Any<DataRefreshStageExecutionMode>(), Arg.Any<TimeSpan>());
    }

    [Test]
    public async Task RefreshData_SendsStageDuration_FromTimeProvider()
    {
        var record = GivenARecord();
        var duration = TimeSpan.FromMilliseconds(fixture.Create<int>());
        donorImporter.When(d => d.ImportDonors(Arg.Any<CancellationToken>())).Do(_ => timeProvider.Advance(duration));

        await dataRefreshRunner.RefreshData(record.Id);

        dataRefreshEvents.Received(1)
            .StageCompleted(record.Id, DataRefreshStage.DonorImport, DataRefreshStageExecutionMode.FromScratch, duration);
    }

    [Test]
    public async Task RefreshData_WhenStageThrows_SendsStartedButNotCompletedEvent()
    {
        var record = GivenARecord();
        donorImporter.ImportDonors(default).ThrowsAsyncForAnyArgs(new InvalidOperationException(fixture.Create<string>()));

        var act = () => dataRefreshRunner.RefreshData(record.Id);

        await act.Should().ThrowAsync<InvalidOperationException>();
        dataRefreshEvents.Received(1).StageStarted(record.Id, DataRefreshStage.DonorImport, DataRefreshStageExecutionMode.FromScratch);
        dataRefreshEvents.DidNotReceive()
            .StageCompleted(Arg.Any<int>(), DataRefreshStage.DonorImport, Arg.Any<DataRefreshStageExecutionMode>(), Arg.Any<TimeSpan>());
    }

    [Test]
    public async Task RefreshData_WhenTheHlaVersionReadFails_HasSentTheStartedEventOfTheMetadataDictionaryRefresh()
    {
        // The stage includes the read of the version, so its started event comes first.
        var record = GivenARecord();
        hlaMetadataDictionary.GetLatestStableHlaNomenclatureVersion().Throws(new InvalidOperationException(fixture.Create<string>()));

        var act = () => dataRefreshRunner.RefreshData(record.Id);

        await act.Should().ThrowAsync<InvalidOperationException>();
        dataRefreshEvents.Received(1)
            .StageStarted(record.Id, DataRefreshStage.MetadataDictionaryRefresh, DataRefreshStageExecutionMode.FromScratch);
        dataRefreshEvents.DidNotReceiveWithAnyArgs().StageCompleted(default, default, default, default);
    }

    [Test]
    public async Task RefreshData_WhenTheCompletionOfAStageIsNotWritten_SendsNoCompletedEventForIt()
    {
        var record = GivenARecord();
        dataRefreshHistoryRepository.MarkStageAsComplete(Arg.Any<DataRefreshRecord>(), DataRefreshStage.DonorImport)
            .ThrowsAsync(new InvalidOperationException(fixture.Create<string>()));

        var act = () => dataRefreshRunner.RefreshData(record.Id);

        await act.Should().ThrowAsync<InvalidOperationException>();
        dataRefreshEvents.Received(1).StageStarted(record.Id, DataRefreshStage.DonorImport, DataRefreshStageExecutionMode.FromScratch);
        dataRefreshEvents.DidNotReceive()
            .StageCompleted(Arg.Any<int>(), DataRefreshStage.DonorImport, Arg.Any<DataRefreshStageExecutionMode>(), Arg.Any<TimeSpan>());
    }

    [Test]
    public async Task RefreshData_WithAPendingCompleteDecision_SendsTheCompletedEventOfThePrecomputationForTheDecision()
    {
        var record = GivenAPausedRecordWithAPendingDecision(DataRefreshManualDecision.Complete);

        await dataRefreshRunner.RefreshData(record.Id);

        dataRefreshEvents.Received(1).StageCompletedByManualDecision(
            record.Id, DataRefreshStage.DonorGenotypePrecomputation, DataRefreshManualDecision.Complete);
        dataRefreshEvents.DidNotReceive()
            .StageStarted(Arg.Any<int>(), DataRefreshStage.DonorGenotypePrecomputation, Arg.Any<DataRefreshStageExecutionMode>());
        dataRefreshEvents.DidNotReceive().StageCompleted(
            Arg.Any<int>(), DataRefreshStage.DonorGenotypePrecomputation, Arg.Any<DataRefreshStageExecutionMode>(), Arg.Any<TimeSpan>());
    }

    [Test]
    public async Task RefreshData_WithAPendingRetryDecision_SendsNoCompletedEventForTheDecision()
    {
        var record = GivenAPausedRecordWithAPendingDecision(DataRefreshManualDecision.RetryFailedBatches);

        await dataRefreshRunner.RefreshData(record.Id);

        dataRefreshEvents.DidNotReceiveWithAnyArgs().StageCompletedByManualDecision(default, default, default);
        dataRefreshEvents.Received(1).StageCompleted(
            record.Id, DataRefreshStage.DonorGenotypePrecomputation, DataRefreshStageExecutionMode.Continuation, Arg.Any<TimeSpan>());
    }

    [Test]
    public async Task RefreshData_WhenPrecomputationPauses_SendsNoCompletedEventForIt()
    {
        var record = GivenARecord();
        GivenThePrecomputationAwaitsAManualDecision();
        GivenTheScaleDownStarts();

        await dataRefreshRunner.RefreshData(record.Id);

        dataRefreshEvents.Received(1)
            .StageStarted(record.Id, DataRefreshStage.DonorGenotypePrecomputation, DataRefreshStageExecutionMode.FromScratch);
        dataRefreshEvents.DidNotReceive().StageCompleted(
            Arg.Any<int>(), DataRefreshStage.DonorGenotypePrecomputation, Arg.Any<DataRefreshStageExecutionMode>(), Arg.Any<TimeSpan>());
        foreach (var laterStage in new[] { DataRefreshStage.DatabaseScalingTearDown, DataRefreshStage.QueuedDonorUpdateProcessing })
        {
            dataRefreshEvents.DidNotReceive().StageStarted(Arg.Any<int>(), laterStage, Arg.Any<DataRefreshStageExecutionMode>());
            dataRefreshEvents.DidNotReceive()
                .StageCompleted(Arg.Any<int>(), laterStage, Arg.Any<DataRefreshStageExecutionMode>(), Arg.Any<TimeSpan>());
        }
    }

    [Test]
    public async Task RefreshData_WhenPrecomputationIsTurnedOff_SendsStartedAndCompletedEvent()
    {
        precomputationSwitchSettings.Enabled = false;
        var record = GivenARecord();

        await dataRefreshRunner.RefreshData(record.Id);

        dataRefreshEvents.Received(1)
            .StageStarted(record.Id, DataRefreshStage.DonorGenotypePrecomputation, DataRefreshStageExecutionMode.FromScratch);
        dataRefreshEvents.Received(1).StageCompleted(
            record.Id, DataRefreshStage.DonorGenotypePrecomputation, DataRefreshStageExecutionMode.FromScratch, Arg.Any<TimeSpan>());
    }
}
