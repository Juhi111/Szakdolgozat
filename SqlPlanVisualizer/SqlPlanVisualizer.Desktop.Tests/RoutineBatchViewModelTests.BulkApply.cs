using System.IO;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineBulkApplyViewModelTests
{
    [Fact]
    public async Task BulkApplySavesVerifiedSnapshotSequentiallyWithoutOpeningEachPreview()
    {
        var f = await MeasuredRoutines(3);
        var reports = f.Vm.Items.Select(item => item.Report).ToArray();
        Assert.True(f.Vm.CanSaveSelected);
        Assert.All(f.Vm.Items, item => { Assert.True(item.CanSaveVerified); Assert.False(item.IsPreviewVisible); });
        var firstSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Service.ApplyHandler = call => call.Plan.Source.Routine.Oid == 1 ? firstSave.Task : Task.CompletedTask;

        var running = RoutineWorkflowFake.ExecuteAsync(f.Vm.SaveSelectedCommand);

        Assert.Single(f.Service.Applications);
        Assert.True(f.Vm.IsApplying);
        Assert.False(f.Vm.CanSaveSelected);
        Assert.All(f.Vm.Items, item => Assert.False(item.CanEdit));
        firstSave.SetResult();
        await running;

        Assert.Equal(new uint[] { 1, 2, 3 }, f.Service.Applications.Select(call => call.Plan.Source.Routine.Oid));
        Assert.Equal(reports, f.Service.Applications.Select(call => call.Report));
        Assert.All(f.Service.Applications, call => Assert.Equal("source", call.Source.Database));
        Assert.All(f.Vm.Items, item => { Assert.True(item.IsApplied); Assert.False(item.IsPreviewVisible); Assert.False(item.CanSaveVerified); });
        Assert.Contains("3 rutin mentve", f.Vm.Status);
        Assert.False(f.Vm.IsBusy);
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(3, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task BulkApplySkipsFailedEmptyUntestedIncompleteStaleAndPreviouslySavedRoutines()
    {
        var f = await ScannedRoutines(8);
        foreach (var item in f.Vm.Items.Take(6)) item.Cases[0].Parameters[0].SqlValue = "42";
        await f.Vm.TestItemAsync(f.Vm.Items[0]);
        f.Service.CheckStatus = ResultCheckStatus.Different;
        await f.Vm.TestItemAsync(f.Vm.Items[1]);
        f.Service.CheckStatus = ResultCheckStatus.Inconclusive;
        await f.Vm.TestItemAsync(f.Vm.Items[2]);
        f.Service.CheckStatus = ResultCheckStatus.MatchingRows;
        f.Service.EmptyArguments.Add("0");
        f.Vm.Items[3].Cases[0].Parameters[0].SqlValue = "0";
        await f.Vm.TestItemAsync(f.Vm.Items[3]);
        var staleReply = new TaskCompletionSource<RoutineTestReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Service.TestReply = staleReply;
        var staleTest = f.Vm.TestItemAsync(f.Vm.Items[5]);
        staleReply.SetResult(RoutineWorkflowFake.Result(f.Service.Tests[^1]) with { RequestFingerprint = "stale" });
        await staleTest;
        Assert.Null(f.Vm.Items[5].Report);
        Assert.Contains("nem ehhez", f.Vm.Items[5].Status);
        var saved = f.Vm.Items[7];
        saved.Cases[0].Parameters[0].SqlValue = "42";
        await f.Vm.TestItemAsync(saved);
        await RoutineWorkflowFake.ExecuteAsync(saved.PreviewCommand);
        f.Vm.Items[0].IsSelectedForSave = false;
        await f.Vm.SaveSelectedAsync();
        f.Vm.Items[0].IsSelectedForSave = true;

        await f.Vm.SaveSelectedAsync();

        Assert.Equal(new uint[] { 8, 1 }, f.Service.Applications.Select(call => call.Plan.Source.Routine.Oid));
        Assert.True(f.Vm.Items[0].IsApplied);
        Assert.All(f.Vm.Items.Skip(1).Take(6), item => Assert.False(item.IsApplied));
        Assert.Contains("1 rutin mentve", f.Vm.Status);
        Assert.Contains("0 rutin kimaradt", f.Vm.Status);
        Assert.False(f.Vm.CanSaveSelected);
    }

    [Fact]
    public async Task FailureAndUncertainCommitDoNotUndoSavedRoutinesOrRetryThem()
    {
        var f = await MeasuredRoutines(4);
        f.Service.ApplyHandler = call => call.Plan.Source.Routine.Oid switch
        {
            2 => Task.FromException(new InvalidOperationException("A rutin időközben megváltozott.")),
            3 => Task.FromException(new RoutineCommitUncertainException("A véglegesítés kimenetele nem ismert.", new IOException("Connection lost"))),
            _ => Task.CompletedTask
        };

        await f.Vm.SaveSelectedAsync();

        Assert.Equal(new uint[] { 1, 2, 3, 4 }, f.Service.Applications.Select(call => call.Plan.Source.Routine.Oid));
        Assert.True(f.Vm.Items[0].IsApplied);
        Assert.Null(f.Vm.Items[1].Report);
        Assert.True(f.Vm.Items[1].CanTest);
        Assert.True(f.Vm.Items[2].IsFinished);
        Assert.False(f.Vm.Items[2].IsApplied);
        Assert.False(f.Vm.Items[2].CanTest);
        Assert.True(f.Vm.Items[3].IsApplied);
        Assert.Contains("2 rutin mentve", f.Vm.Status);
        Assert.Contains("1 mentés nem sikerült", f.Vm.Status);
        Assert.Contains("1 mentés kimenetele bizonytalan", f.Vm.Status);
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(4, f.Service.ApplyCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationStopsRemainingSavesAndKeepsAnyAcknowledgedCommit(bool committedBeforeCancellationArrived)
    {
        var f = await MeasuredRoutines(3);
        var secondSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var lastReport = f.Vm.Items[2].Report;
        f.Service.ApplyHandler = call => call.Plan.Source.Routine.Oid == 2 ? secondSave.Task : Task.CompletedTask;
        var running = f.Vm.SaveSelectedAsync();
        Assert.Equal(2, f.Service.ApplyCalls);

        f.Vm.Cancel();
        Assert.True(f.Service.LastToken.IsCancellationRequested);
        if (committedBeforeCancellationArrived) secondSave.SetResult();
        else secondSave.SetException(new OperationCanceledException());
        await running;

        Assert.Equal(2, f.Service.ApplyCalls);
        Assert.True(f.Vm.Items[0].IsApplied);
        Assert.Equal(committedBeforeCancellationArrived, f.Vm.Items[1].IsApplied);
        Assert.False(f.Vm.Items[2].IsApplied);
        Assert.Same(lastReport, f.Vm.Items[2].Report);
        Assert.Contains("A mentés megszakadt", f.Vm.Status);
        Assert.Contains("1 mentés nem indult el", f.Vm.Status);
        Assert.Contains(committedBeforeCancellationArrived ? "2 rutin mentve" : "1 rutin mentve", f.Vm.Status);
        Assert.False(f.Vm.IsBusy);
        if (!committedBeforeCancellationArrived) Assert.Null(f.Vm.Items[1].Report);
    }

    [Theory]
    [InlineData("connection")]
    [InlineData("reset")]
    [InlineData("parameter")]
    public async Task ContextChangeStopsTheSnapshotWithoutHidingAnAlreadyCommittedSave(string change)
    {
        var f = await MeasuredRoutines(2);
        var items = f.Vm.Items.ToArray();
        var firstSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Service.ApplyHandler = _ => firstSave.Task;
        var running = f.Vm.SaveSelectedAsync();
        switch (change)
        {
            case "connection": f.SourceSession.Clear(); f.Vm.RefreshConnection(); break;
            case "reset": f.Vm.Reset(); break;
            case "parameter": items[1].Cases[0].Parameters[0].SqlValue = "7"; break;
        }
        Assert.True(f.Service.LastToken.IsCancellationRequested);
        Assert.True(f.Vm.IsApplying);
        firstSave.SetResult();
        await running;

        Assert.Single(f.Service.Applications);
        Assert.True(items[0].IsApplied);
        Assert.False(items[1].IsApplied);
        Assert.False(f.Vm.IsApplying);
        Assert.False(f.Vm.IsBusy);
        if (change != "parameter")
        {
            Assert.Empty(f.Vm.Items);
            Assert.DoesNotContain("rutin mentve", f.Vm.Status);
        }
    }

    [Fact]
    public async Task MeasurementSummaryCountsReturnedUnsaveableReportsAsUnsuccessful()
    {
        var f = await ScannedRoutines(1);
        f.Vm.Items[0].Cases[0].Parameters[0].SqlValue = "42";
        f.Service.CheckStatus = ResultCheckStatus.Inconclusive;

        await f.Vm.ReviewAsync();

        Assert.NotNull(f.Vm.Items[0].Report);
        Assert.Contains("0 rutin menthető", f.Vm.Status);
        Assert.Contains("1 rutinnál az ellenőrzés vagy mérés nem adott menthető eredményt", f.Vm.Status);
        Assert.False(f.Vm.CanSaveSelected);
    }

    [Fact]
    public async Task SuggestionSuccessIsQuietButPartialSamplingDiagnosticsRemainVisible()
    {
        var f = await ScannedRoutines(1);
        await f.Vm.SuggestTestCasesAsync(f.Vm.Items[0]);
        Assert.False(f.Vm.HasStatus);
        Assert.False(f.Vm.Items[0].HasStatus);
        const string note = "Egy adatmintát nem sikerült lekérni; ellenőrizd a javasolt értékeket.";
        f.Service.SuggestedValues = new([new("Új javaslat", ["8"])], note);

        await f.Vm.SuggestTestCasesAsync(f.Vm.Items[0]);

        Assert.Equal(note, f.Vm.Items[0].Status);
        Assert.Equal(note, f.Vm.Status);
        Assert.True(f.Vm.HasStatus);
    }

    private static async Task<RoutineWorkspaceFixture> MeasuredRoutines(int count)
    {
        var f = await ScannedRoutines(count);
        foreach (var item in f.Vm.Items) item.Cases[0].Parameters[0].SqlValue = "42";
        await f.Vm.ReviewAsync();
        return f;
    }

    private static async Task<RoutineWorkspaceFixture> ScannedRoutines(int count)
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = Enumerable.Range(1, count).Select(i => RoutineWorkflowFake.Source((uint)i, "routine_" + i)).ToArray();
        await f.PrepareAsync();
        return f;
    }
}
