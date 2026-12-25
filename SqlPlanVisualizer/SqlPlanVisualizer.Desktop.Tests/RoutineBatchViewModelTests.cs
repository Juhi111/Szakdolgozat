using System.IO;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineBatchViewModelTests
{
    internal static async Task<(RoutineBatchViewModel ViewModel, RoutineWorkflowFake Service)> CreateMeasuredForPresentationAsync()
    {
        var f = new RoutineWorkspaceFixture();
        await f.PrepareAsync();
        f.Vm.Items[0].Cases[0].Parameters[0].SqlValue = "42";
        await f.Vm.ReviewAsync();
        return (f.Vm, f.Service);
    }

    [Fact]
    public async Task PresentationObjectsAreStableUntilTheReportOrInputsChange()
    {
        var f = new RoutineWorkspaceFixture();
        await f.PrepareAsync();
        var item = Assert.Single(f.Vm.Items);
        item.Cases[0].Parameters[0].SqlValue = "42";
        await f.Vm.ReviewAsync();
        Assert.True(item.CanSaveVerified);
        Assert.Same(item.TestResults, item.TestResults);
        Assert.Same(item.ChangeSummary, item.ChangeSummary);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        var display = item.DefinitionDisplay;
        Assert.NotNull(display);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        Assert.Same(display, item.DefinitionDisplay);
        item.Cases[0].Parameters[0].SqlValue = "43";
        Assert.False(item.CanSaveVerified);
        Assert.Empty(item.TestResults);
        Assert.False(item.IsPreviewVisible);
    }

    [Fact]
    public async Task PreparationBuildsSelectChangesWithoutTestingOrChangingTheDatabase()
    {
        var f = new RoutineWorkspaceFixture();
        await f.PrepareAsync();
        var item = Assert.Single(f.Vm.Items);
        Assert.Equal(f.Catalog.Source, Assert.Single(f.Service.Prepared));
        Assert.Contains("DECLARE", item.Plan.Source.Definition);
        Assert.Contains("BEGIN", item.Plan.ReplacementDefinition);
        Assert.Contains("p_id", item.Plan.ReplacementDefinition);
        Assert.Single(item.Plan.Changes);
        Assert.False(item.CanTest);
        Assert.Equal("Tesztelhető", item.TestabilityLabel);
        Assert.True(f.Vm.CanReview);
        Assert.Empty(f.Service.Tests);
        Assert.Equal(0, f.Service.ApplyCalls);
        item.Cases[0].Parameters[0].SqlValue = "42";
        Assert.True(item.CanTest);
        Assert.Equal("Tesztelhető", item.TestabilityLabel);
        Assert.True(f.Vm.CanReview);
        Assert.Empty(f.Service.Tests);
    }

    [Fact]
    public async Task ShortRoutineNamesPreserveOverloadIdentityAndSelectedTestInputs()
    {
        var f = new RoutineWorkspaceFixture();
        var first = RoutineWorkflowFake.Source(1, "same_name");
        var second = RoutineWorkflowFake.Source(2, "same_name");
        second = second with { Routine = second.Routine with { Arguments = "p_id bigint" } };
        f.Catalog.Sources = [first, second];
        await f.PrepareAsync();
        Assert.Equal(2, f.Vm.Items.Count);
        Assert.All(f.Vm.Items, item => Assert.Equal("public.same_name", item.ListTitle));
        Assert.NotEqual(f.Vm.Items[0].Title, f.Vm.Items[1].Title);
        f.Vm.Items[0].Cases[0].Parameters[0].SqlValue = "7";
        f.Vm.SelectedItem = f.Vm.Items[1];
        f.Vm.SelectedItem.Cases[0].Parameters[0].SqlValue = "42";
        await f.Vm.TestItemAsync(f.Vm.SelectedItem);
        var request = Assert.Single(f.Service.Tests);
        Assert.Equal(second.Routine, request.Plan.Source.Routine);
        Assert.Equal("42", Assert.Single(Assert.Single(request.Cases).Arguments));
        Assert.Equal("7", f.Vm.Items[0].Cases[0].Parameters[0].SqlValue);
        Assert.Null(f.Vm.Items[0].Report);
    }

    [Fact]
    public async Task SingleAndBatchUseTheSameSelectPreparationAndMeasurementContract()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var single = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(single);
        var first = Assert.Single(f.Service.Tests);
        Assert.Equal(f.Catalog.Source.Definition, first.Plan.Source.Definition);
        Assert.Equal("42", Assert.Single(Assert.Single(first.Cases).Arguments));
        Assert.Equal("source", first.Source.Database);
        Assert.True(single.Report!.CanApply);

        await f.PrepareAsync();
        var batch = Assert.Single(f.Vm.Items);
        batch.Cases[0].Parameters[0].SqlValue = "42";
        await f.Vm.ReviewAsync();
        Assert.Equal(2, f.Service.Prepared.Count);
        Assert.Equal(2, f.Service.Tests.Count);
        var second = f.Service.Tests[1];
        Assert.Equal(first.Plan.Source, second.Plan.Source);
        Assert.Equal(first.Plan.ReplacementDefinition, second.Plan.ReplacementDefinition);
        Assert.Equal(first.Cases[0].Arguments, second.Cases[0].Arguments);
        Assert.Equal(first.Pairs, second.Pairs);
        Assert.Equal(first.Source.Database, second.Source.Database);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task BatchTestsReadyRoutinesSequentiallyWithTheSameItemRunner()
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = [f.Catalog.Source, RoutineWorkflowFake.Source(2, "second")];
        await f.PrepareAsync();
        Assert.Equal(2, f.Vm.Items.Count);
        foreach (var item in f.Vm.Items) item.Cases[0].Parameters[0].SqlValue = "42";
        f.Service.TestReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task running = f.Vm.ReviewAsync();
        Assert.Single(f.Service.Tests);
        Assert.True(f.Vm.IsBusy);
        f.Service.TestReply.SetResult(RoutineWorkflowFake.Result(f.Service.Tests[0]));
        await running;
        Assert.Equal(new uint[] { 1, 2 }, f.Service.Tests.Select(t => t.Plan.Source.Routine.Oid));
        Assert.All(f.Vm.Items, item => Assert.NotNull(item.Report));
        Assert.False(f.Vm.IsBusy);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task MeasuredSelectPlansOpenTheMatchingChangeAndCannotOpenAfterInputsChange()
    {
        var f = new RoutineWorkspaceFixture();
        RoutineSqlChange? openedChange = null;
        RoutineCaseTestReport? openedResult = null;
        f.Vm.PlansRequested = (change, result) => { openedChange = change; openedResult = result; return Task.CompletedTask; };
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        var row = Assert.Single(item.TestResults);
        Assert.True(row.HasPlans);
        await RoutineWorkflowFake.ExecuteAsync(row.OpenPlansCommand);
        Assert.Same(Assert.Single(item.Changes), openedChange);
        Assert.Same(Assert.Single(item.Report!.Cases), openedResult);
        openedResult = null;
        item.Cases[0].Parameters[0].SqlValue = "7";
        await RoutineWorkflowFake.ExecuteAsync(row.OpenPlansCommand);
        Assert.Null(openedResult);
    }

    [Fact]
    public async Task MalformedMeasuredPlanShowsItsReasonWithoutCrashingOrDiscardingResults()
    {
        var f = new RoutineWorkspaceFixture();
        const string message = "A mért terv JSON-ja hibás.";
        f.Vm.PlansRequested = (_, _) => throw new FormatException(message);
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        var report = item.Report;
        await RoutineWorkflowFake.ExecuteAsync(Assert.Single(item.TestResults).OpenPlansCommand);
        Assert.Equal(message, f.Vm.Status);
        Assert.Equal(message, item.Status);
        Assert.Same(report, item.Report);
        Assert.Single(f.Service.Tests);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task SkippedSelectKeepsItsReasonAndSuccessfulMeasurementsWithoutAllowingRoutineApplication()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.IncludeBlockedSelect = true;
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        Assert.True(item.CanTest);
        await f.Vm.TestItemAsync(item);
        Assert.Equal(2, item.TestResults.Count);
        Assert.True(item.TestResults[0].HasPlans);
        Assert.False(item.TestResults[1].HasPlans);
        Assert.Contains("helyi változó", item.TestResults[1].Message);
        Assert.Null(item.TestResults[1].Benchmark);
        Assert.False(item.Report!.CanApply);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        Assert.False(item.CanSaveVerified);
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task MultipleCasesReachTheCommonServiceAndEditingAnyCaseInvalidatesTheReport()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await RoutineWorkflowFake.ExecuteAsync(item.AddCaseCommand);
        Assert.Equal(2, item.Cases.Count);
        item.Cases[1].Name = "Másik ág";
        item.Cases[1].Parameters[0].SqlValue = "7";
        await f.Vm.TestItemAsync(item);
        var test = Assert.Single(f.Service.Tests);
        Assert.Equal(new[] { "42", "7" }, test.Cases.Select(c => c.Arguments[0]));
        Assert.Equal("Másik ág", test.Cases[1].Name);
        Assert.Equal(2, item.Report!.Cases.Count);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        Assert.True(item.CanSaveVerified);
        item.Cases[1].Parameters[0].SqlValue = "8";
        Assert.Null(item.Report);
        Assert.False(item.CanSaveVerified);
        Assert.False(item.IsPreviewVisible);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task SelectedDatabaseIsEnoughForMeasurementWithoutASeparateTestConnection()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        Assert.True(item.CanTest);
        Assert.True(f.Vm.CanReview);
        await f.Vm.TestItemAsync(item);
        Assert.Equal("source", Assert.Single(f.Service.Tests).Source.Database);
        Assert.Equal("source", item.Report!.TestTarget);
        Assert.True(item.Report.CanApply);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        Assert.True(item.CanSaveVerified);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task SingleAndBulkMeasurementAlwaysUseFivePairs()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        await f.Vm.ReviewAsync();
        Assert.Equal(2, f.Service.Tests.Count);
        Assert.All(f.Service.Tests, test => Assert.Equal(5, test.Pairs));
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        Assert.True(item.CanSaveVerified);
    }

    [Fact]
    public async Task SourceConnectionOrSchemaChangeDiscardsTheOldRoutineList()
    {
        var f = new RoutineWorkspaceFixture();
        await f.PrepareAsync();
        f.Vm.SchemaFilter = "other";
        Assert.Empty(f.Vm.Items);
        await f.PrepareAsync();
        Assert.Single(f.Vm.Items);
        f.SourceSession.Clear();
        f.Vm.RefreshConnection();
        Assert.Empty(f.Vm.Items);
        Assert.False(f.Vm.CanScan);
    }

    [Fact]
    public async Task LateScanAfterSchemaChangeCannotPublish()
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.ScanReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task running = f.Vm.ScanAsync();
        f.Vm.SchemaFilter = "changed";
        f.Catalog.ScanReply.SetResult([f.Catalog.Source]);
        await running;
        Assert.Empty(f.Vm.Items);
        Assert.False(f.Vm.IsBusy);
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("case-name")]
    [InlineData("source-connection")]
    [InlineData("cancel")]
    public async Task LateTestCannotRestoreInvalidatedOrCancelledEvidence(string change)
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        f.Service.TestReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task running = f.Vm.TestItemAsync(item);
        var call = Assert.Single(f.Service.Tests);
        switch (change)
        {
            case "parameter": item.Cases[0].Parameters[0].SqlValue = "7"; break;
            case "case-name": item.Cases[0].Name = "Changed case"; break;
            case "source-connection": f.SourceSession.Set(new() { Database = "changed_source", Username = "tester" }, ""); f.Vm.RefreshConnection(); break;
            case "cancel": f.Vm.Cancel(); break;
        }
        f.Service.TestReply.SetResult(RoutineWorkflowFake.Result(call));
        await running;
        Assert.Null(item.Report);
        Assert.False(item.CanSaveVerified);
        Assert.False(f.Vm.IsBusy);
    }

    [Theory]
    [InlineData(ResultCheckStatus.Different, true)]
    [InlineData(ResultCheckStatus.Inconclusive, true)]
    [InlineData(ResultCheckStatus.MatchingRows, false)]
    public async Task IncompleteVerificationNeverEnablesSourceApplication(ResultCheckStatus status, bool observable)
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.CheckStatus = status;
        f.Service.Observable = observable;
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        Assert.False(item.Report!.CanApply);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        Assert.False(item.CanSaveVerified);
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task SourceApplicationRequiresVerifiedReportAndExplicitSaveAndCannotRepeat()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(0, f.Service.ApplyCalls);
        await f.Vm.TestItemAsync(item);
        Assert.True(item.CanSaveVerified);
        Assert.Equal(0, f.Service.ApplyCalls);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        Assert.True(item.CanSaveVerified);
        f.Service.ApplyReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var applying = f.Vm.SaveSelectedAsync();
        Assert.True(item.IsApplying);
        Assert.False(item.CanSaveVerified);
        f.Service.ApplyReply.SetResult();
        await applying;
        Assert.True(item.IsApplied);
        Assert.Equal("Mentve", item.Status);
        Assert.Contains("1 rutin mentve", f.Vm.Status);
        Assert.False(item.HasStatus);
        Assert.False(item.CanSaveVerified);
        Assert.False(item.IsApplying);
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(1, f.Service.ApplyCalls);
        Assert.Equal("source", f.Service.AppliedTo!.Database);
    }

    [Fact]
    public async Task ProgressPostedBeforeCompletionCannotOverwriteTheFinalResult()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        var queued = new QueuedProgressContext();
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(queued);
            // A tesztszolgáltatás szinkron módon befejeződik, de a Progress<T> később küldi az üzenetet.
            var testing = f.Vm.TestItemAsync(item);
            Assert.True(testing.IsCompletedSuccessfully);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        Assert.True(item.Report!.CanApply);
        queued.Deliver();
        Assert.Equal(item.Report.Message, item.Status);
    }

    [Fact]
    public async Task ProgressDuringFinalMeasurementNotificationCannotOverwriteTheResult()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        var queued = new QueuedProgressContext();
        bool delivered = false;
        item.PropertyChanged += (_, args) =>
        {
            if (delivered || args.PropertyName != nameof(item.Status) || item.Report is null || item.Status != item.Report.Message) return;
            delivered = true;
            queued.Deliver();
        };
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(queued);
            Assert.True(f.Vm.TestItemAsync(item).IsCompletedSuccessfully);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        Assert.True(delivered);
        Assert.Equal(item.Report!.Message, item.Status);
        Assert.False(item.IsTesting);
    }

    private sealed class QueuedProgressContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _pending = new();
        public override void Post(SendOrPostCallback callback, object? state) => _pending.Enqueue((callback, state));
        public void Deliver()
        {
            while (_pending.TryDequeue(out var pending)) pending.Callback(pending.State);
        }
    }

    [Fact]
    public async Task AReportForDifferentInputsIsRejectedBeforeApplication()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        f.Service.TestReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var testing = f.Vm.TestItemAsync(item);
        var report = RoutineWorkflowFake.Result(Assert.Single(f.Service.Tests)) with { RequestFingerprint = "stale-report" };
        f.Service.TestReply.SetResult(report);
        await testing;
        Assert.Null(item.Report);
        Assert.Contains("nem ehhez", item.Status);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrUncertainApplicationNeverClaimsSuccessOrAllowsImmediateRetry(bool uncertain)
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        f.Service.ApplyReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var applying = f.Vm.SaveSelectedAsync();
        Assert.True(f.Vm.IsApplying);
        Assert.False(item.CanEdit);
        Exception failure = uncertain
            ? new RoutineCommitUncertainException("A mentés eredménye nem ismert. Töltsd be újra a rutint.", new IOException("Connection lost"))
            : new InvalidOperationException("A forrásrutin időközben megváltozott.");
        f.Service.ApplyReply.SetException(failure);
        await applying;
        Assert.False(f.Vm.IsApplying);
        Assert.False(item.IsApplied);
        Assert.False(item.CanSaveVerified);
        Assert.Equal(failure.Message, item.Status);
        await f.Vm.SaveSelectedAsync();
        Assert.Equal(1, f.Service.ApplyCalls);
        if (uncertain) { Assert.False(item.CanTest); Assert.False(f.Vm.CanReview); }
        else Assert.Null(item.Report);
    }

    [Fact]
    public async Task CancelledApplicationRequiresAnotherSelectMeasurement()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        f.Service.ApplyReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var applying = f.Vm.SaveSelectedAsync();
        f.Vm.Cancel();
        Assert.True(f.Service.LastToken.IsCancellationRequested);
        f.Service.ApplyReply.SetException(new OperationCanceledException());
        await applying;
        Assert.Null(item.Report);
        Assert.False(item.IsApplied);
        Assert.False(item.CanSaveVerified);
        Assert.True(item.CanTest);
        Assert.False(f.Vm.IsApplying);
        Assert.Equal(1, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task SourceRefreshCannotHideAnOutstandingApplication()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        f.Service.ApplyReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var applying = f.Vm.SaveSelectedAsync();
        f.SourceSession.Set(new() { Database = "another_source", Username = "tester" }, "");
        f.Vm.RefreshConnection();
        Assert.Empty(f.Vm.Items);
        Assert.True(f.Vm.IsApplying);
        Assert.True(f.Vm.IsBusy);
        Assert.Equal("source", f.Service.AppliedTo!.Database);
        // A szerveroldali véglegesítés a megszakítás megérkezésekor már befejeződhetett.
        f.Service.ApplyReply.SetResult();
        await applying;
        Assert.False(f.Vm.IsApplying);
        Assert.False(f.Vm.IsBusy);
        Assert.True(item.IsApplied);
        Assert.Equal(1, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task UnsupportedAndUnchangedRoutinesExplainWhyNoTestIsStarted()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.AllowTesting = false;
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        Assert.True(item.Plan.HasChanges);
        Assert.False(item.CanTest);
        Assert.Equal("Nem tesztelhető", item.TestabilityLabel);
        Assert.Equal(item.Plan.TestBlockReason, item.Status);
        await f.Vm.TestItemAsync(item);
        Assert.Empty(f.Service.Tests);
        f.Service.ProduceChanges = false;
        await f.PrepareAsync();
        Assert.Empty(f.Vm.Items);
        Assert.Contains("Nincs alkalmazható átírás", Assert.Single(f.Vm.Skipped).Reason);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task FailedTestShowsItsReasonAndNeverCallsApply()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        f.Service.TestReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var testing = f.Vm.TestItemAsync(item);
        f.Service.TestReply.SetException(new InvalidOperationException("A rutin definíciója megváltozott."));
        await testing;
        Assert.Null(item.Report);
        Assert.False(item.CanSaveVerified);
        Assert.Contains("megváltozott", item.Status);
        Assert.Equal(0, f.Service.ApplyCalls);
    }
}

internal sealed class RoutineWorkspaceFixture
{
    public DatabaseSession SourceSession { get; } = new();
    public RoutineWorkflowCatalog Catalog { get; } = new();
    public RoutineWorkflowFake Service { get; } = new();
    public RoutineBatchViewModel Vm { get; }
    public async Task PrepareAsync()
    {
        await Vm.ScanAsync();
        foreach (var candidate in Vm.Candidates) candidate.IsSelected = true;
        await Vm.PrepareSelectedAsync();
    }
    public RoutineWorkspaceFixture()
    {
        SourceSession.Set(new() { Host = "localhost", Database = "source", Username = "tester" }, "source-only-password");
        Vm = new(Catalog, SourceSession, Service);
    }
}

internal sealed class RoutineWorkflowCatalog : IRoutineCatalogService
{
    public RoutineSource Source { get; } = RoutineWorkflowFake.Source();
    public IReadOnlyList<RoutineSource>? Sources { get; set; }
    public TaskCompletionSource<IReadOnlyList<RoutineSource>>? ScanReply { get; set; }
    public int DefinitionCalls { get; private set; }
    public string LastName { get; private set; } = "";
    public string LastSchema { get; private set; } = "";
    public async Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default)
    {
        LastName = name; LastSchema = schema;
        var sources = ScanReply is null ? Sources ?? [Source] : await ScanReply.Task;
        return sources.Select(source => source.Routine).ToArray();
    }
    public Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default)
        { DefinitionCalls++; return Task.FromResult((Sources ?? [Source]).FirstOrDefault(source => source.Routine == routine)?.Definition); }
}

internal sealed class RoutineWorkflowFake : IRoutineOptimizationService
{
    public sealed record TestCall(RoutineOptimizationPlan Plan, IReadOnlyList<RoutineTestCase> Cases, int Pairs, DatabaseConnectionOptions Source);
    public List<RoutineSource> Prepared { get; } = [];
    public List<TestCall> Tests { get; } = [];
    public sealed record SuggestionCall(RoutineOptimizationPlan Plan, IReadOnlyList<string> Arguments, DatabaseConnectionOptions Source);
    public List<SuggestionCall> Suggestions { get; } = [];
    public TaskCompletionSource<RoutineTestValueSuggestions>? SuggestionReply { get; set; }
    public Func<SuggestionCall, Task<RoutineTestValueSuggestions>>? SuggestionHandler { get; set; }
    public RoutineTestValueSuggestions SuggestedValues { get; set; } = new([new("Adatból választott eset", ["7"])], "");
    public HashSet<string> EmptyArguments { get; } = [];
    public TaskCompletionSource<RoutineTestReport>? TestReply { get; set; }
    public TaskCompletionSource? ApplyReply { get; set; }
    public sealed record ApplyCall(RoutineOptimizationPlan Plan, RoutineTestReport Report, DatabaseConnectionOptions Source, CancellationToken Token);
    public List<ApplyCall> Applications { get; } = [];
    public Func<ApplyCall, Task>? ApplyHandler { get; set; }
    public int ApplyCalls { get; private set; }
    public DatabaseConnectionOptions? AppliedTo { get; private set; }
    public ResultCheckStatus CheckStatus { get; set; } = ResultCheckStatus.MatchingRows;
    public bool Observable { get; set; } = true;
    public bool ProduceChanges { get; set; } = true;
    public bool AllowTesting { get; set; } = true;
    public bool IncludeBlockedSelect { get; set; }
    public IReadOnlyList<RoutineInputParameter>? InputParameters { get; set; }
    public CancellationToken LastToken { get; private set; }

    public static RoutineSource Source(uint oid = 1, string name = "demo") => new(new(oid, "public", name, "f", "p_id integer"),
        $"CREATE FUNCTION public.{name}(p_id integer) RETURNS SETOF integer LANGUAGE plpgsql AS $$ DECLARE v_id integer := p_id; BEGIN IF v_id IS NOT NULL THEN RETURN QUERY SELECT id FROM public.items WHERE id=p_id AND status IN ('paid','paid'); END IF; END $$;");

    public RoutineOptimizationPlan Prepare(RoutineSource source)
    {
        Prepared.Add(source);
        var suggestion = new SqlRewriteSuggestion { RuleId = "SINGLETON_IN_REWRITE", Title = "Egyszerűbb feltétel", OriginalSql = "SELECT id FROM public.items WHERE id=p_id AND status IN ('paid','paid')", SuggestedSql = "SELECT id FROM public.items WHERE id=p_id AND status = 'paid'", Explanation = "Az ismétlődő értékeket elhagyjuk.", Preconditions = "" };
        IReadOnlyList<RoutineSqlChange> changes = ProduceChanges ? [new(1, "RETURN QUERY", suggestion.OriginalSql, suggestion.SuggestedSql, suggestion)] : [];
        if (IncludeBlockedSelect && ProduceChanges)
            changes = [.. changes, new RoutineSqlChange(2, "SELECT INTO", suggestion.OriginalSql, suggestion.SuggestedSql, suggestion)
            { CanTest = false, TestBlockReason = "A SELECT helyi változó értékét használja." }];
        return new(source, "plpgsql", InputParameters ?? [new("p_id", "integer")], changes,
            ProduceChanges ? source.Definition.Replace("status IN ('paid','paid')", "status = 'paid'") : source.Definition,
            [], AllowTesting && ProduceChanges, ProduceChanges ? "Ez a SELECT önállóan nem mérhető." : "Nincs alkalmazható átírás.");
    }

    public async Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
        DatabaseConnectionOptions sourceOptions, string sourcePassword,
        IProgress<string>? progress = null, CancellationToken token = default)
    {
        var call = new TestCall(plan, cases.Select(test => new RoutineTestCase(test.Name, test.Arguments.ToArray())).ToArray(), measurementPairs, sourceOptions.Copy());
        Tests.Add(call);
        LastToken = token;
        progress?.Report("A SELECT-ek ellenőrzése és mérése folyamatban…");
        var pending = TestReply;
        var report = pending is null ? Result(call, CheckStatus, Observable, EmptyArguments) : await pending.Task;
        if (ReferenceEquals(TestReply, pending)) TestReply = null;
        return report;
    }

    public async Task<RoutineTestValueSuggestions> SuggestTestCasesAsync(RoutineOptimizationPlan plan, IReadOnlyList<string> currentArguments,
        DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default)
    {
        var call = new SuggestionCall(plan, currentArguments.ToArray(), sourceOptions.Copy());
        Suggestions.Add(call);
        LastToken = token;
        progress?.Report("Tesztértékek keresése az érintett táblákban…");
        if (SuggestionHandler is not null) return await SuggestionHandler(call);
        var pending = SuggestionReply;
        var result = pending is null ? SuggestedValues : await pending.Task;
        if (ReferenceEquals(SuggestionReply, pending)) SuggestionReply = null;
        return result;
    }

    public async Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions, string sourcePassword, CancellationToken token = default)
    {
        ApplyCalls++;
        var source = sourceOptions.Copy();
        AppliedTo = source;
        LastToken = token;
        var call = new ApplyCall(plan, report, source, token);
        Applications.Add(call);
        if (ApplyHandler is not null) { await ApplyHandler(call); return; }
        if (ApplyReply is not null) await ApplyReply.Task;
    }

    public static RoutineTestReport Result(TestCall call, ResultCheckStatus status = ResultCheckStatus.MatchingRows, bool observable = true, IReadOnlySet<string>? emptyArguments = null)
    {
        var request = new RoutineTestRequest(call.Plan.Source.Routine, call.Plan.Source.Definition, call.Plan.ReplacementDefinition, call.Cases, call.Pairs);
        var results = call.Cases.SelectMany(test => call.Plan.Changes.Select(change =>
        {
            if (!change.CanTest)
                return new RoutineCaseTestReport($"{test.Name} · SELECT {change.Number}",
                    new(ResultCheckStatus.NotChecked, change.TestBlockReason), null, change.TestBlockReason, false)
                { SqlNumber = change.Number, OriginalSql = change.OriginalSql, SuggestedSql = change.SuggestedSql };
            long rows = test.Arguments.Any(argument => emptyArguments?.Contains(argument) == true) ? 0 : 2;
            var check = new QueryResultCheck(status, "Ellenőrzés kész.", rows, rows);
            var benchmark = new QueryBenchmark(Enumerable.Range(1, call.Pairs).Select(i => new BenchmarkSample(i, i % 2 == 1, 12, 8)));
            return new RoutineCaseTestReport($"{test.Name} · SELECT {change.Number}", check, benchmark, "A SELECT-ek ellenőrzése elkészült.", observable)
            {
                SqlNumber = change.Number, OriginalSql = change.OriginalSql, SuggestedSql = change.SuggestedSql,
                Execution = new(check, benchmark,
                    "[{\"Plan\":{\"Node Type\":\"Seq Scan\",\"Relation Name\":\"items\",\"Actual Rows\":2,\"Actual Loops\":1,\"Actual Total Time\":12},\"Execution Time\":12}]",
                    "[{\"Plan\":{\"Node Type\":\"Index Scan\",\"Relation Name\":\"items\",\"Actual Rows\":2,\"Actual Loops\":1,\"Actual Total Time\":8},\"Execution Time\":8}]", DateTimeOffset.UtcNow)
            };
        })).ToArray();
        return new(request.Fingerprint, results, DateTimeOffset.UtcNow, call.Source.Database, "A SELECT-ek ellenőrzése és mérése elkészült.");
    }

    public static Task ExecuteAsync(ICommand command) => WpfTestHelpers.ExecuteAsync(command);
}
