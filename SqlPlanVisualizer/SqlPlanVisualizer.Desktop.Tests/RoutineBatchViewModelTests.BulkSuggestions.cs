using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineBulkSuggestionViewModelTests
{
    [Fact]
    public async Task ScanOmitsUnmeasurableRoutinesAndKeepsTheirReasonWithoutRunningThem()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.AllowTesting = false;
        await f.Vm.ScanAsync();
        Assert.Empty(f.Vm.Items);
        Assert.Contains("önállóan nem mérhető", Assert.Single(f.Vm.Skipped).Reason);
        Assert.False(f.Vm.CanSuggestAllTestCases);
        Assert.False(f.Vm.CanTestAll);
        Assert.Empty(f.Service.Tests);
        Assert.Empty(f.Service.Suggestions);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task BulkSuggestionsUseTheSingleRoutineServiceSequentiallyAndEnableSeparateMeasurement()
    {
        var f = await TwoRoutines();
        f.Service.SuggestedValues = new([
            new("First", ["7"], "public.items.id"),
            new("Second", ["8"], "public.items.id"),
            new("Third", ["9"], "public.items.id")], "Javaslatok elkészültek.");
        var reply = new TaskCompletionSource<RoutineTestValueSuggestions>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Service.SuggestionReply = reply;
        Task running = f.Vm.SuggestAllTestCasesAsync();
        Assert.Single(f.Service.Suggestions);
        Assert.True(f.Vm.IsBusy);
        Assert.False(f.Vm.CanSuggestAllTestCases);
        Assert.All(f.Vm.Items, item => Assert.False(item.CanEdit));
        reply.SetResult(f.Service.SuggestedValues);
        await running;
        Assert.Equal(new uint[] { 1, 2 }, f.Service.Suggestions.Select(call => call.Plan.Source.Routine.Oid));
        Assert.All(f.Vm.Items, item =>
        {
            Assert.Equal("7", Assert.Single(item.Cases).Parameters[0].SqlValue);
            Assert.True(item.InputsReady);
            Assert.False(item.IsSuggestingTestCases);
            Assert.Null(item.Report);
        });
        Assert.Contains("2 új teszteset", f.Vm.Status);
        Assert.True(f.Vm.CanTestAll);
        Assert.False(f.Vm.IsBusy);
        Assert.Empty(f.Service.Tests);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task BulkSuggestionContinuesAfterOneRoutineFailsAndKeepsEnteredValues()
    {
        var f = await TwoRoutines();
        f.Vm.Items[0].Cases[0].Parameters[0].SqlValue = "42";
        f.Service.SuggestionHandler = call => call.Plan.Source.Routine.Oid == 1
            ? Task.FromException<RoutineTestValueSuggestions>(new InvalidOperationException("A rutin megváltozott."))
            : Task.FromResult(f.Service.SuggestedValues);
        await f.Vm.SuggestAllTestCasesAsync();
        Assert.Equal(2, f.Service.Suggestions.Count);
        Assert.Equal("42", Assert.Single(f.Vm.Items[0].Cases).Parameters[0].SqlValue);
        Assert.Equal("A rutin megváltozott.", f.Vm.Items[0].Status);
        Assert.Equal("7", Assert.Single(f.Vm.Items[1].Cases).Parameters[0].SqlValue);
        Assert.Contains("1 keresés nem sikerült", f.Vm.Status);
        Assert.Empty(f.Service.Tests);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("parameter")]
    [InlineData("connection")]
    [InlineData("reset")]
    public async Task BulkLateResultsAreDiscardedButPreviouslyAddedCasesSurviveCancellation(string change)
    {
        var f = await TwoRoutines();
        var items = f.Vm.Items.ToArray();
        var reply = new TaskCompletionSource<RoutineTestValueSuggestions>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Service.SuggestionHandler = call => call.Plan.Source.Routine.Oid == 1 ? Task.FromResult(f.Service.SuggestedValues) : reply.Task;
        Task running = f.Vm.SuggestAllTestCasesAsync();
        Assert.Equal(2, f.Service.Suggestions.Count);
        Assert.Equal("7", Assert.Single(items[0].Cases).Parameters[0].SqlValue);
        switch (change)
        {
            case "cancel": f.Vm.Cancel(); break;
            case "parameter": items[1].Cases[0].Parameters[0].SqlValue = "19"; break;
            case "connection": f.SourceSession.Clear(); f.Vm.RefreshConnection(); break;
            case "reset": f.Vm.Reset(); break;
        }
        Assert.True(f.Service.LastToken.IsCancellationRequested);
        reply.SetResult(f.Service.SuggestedValues);
        await running;
        Assert.Equal("7", Assert.Single(items[0].Cases).Parameters[0].SqlValue);
        Assert.Equal(change == "parameter" ? "19" : "", Assert.Single(items[1].Cases).Parameters[0].SqlValue);
        Assert.False(f.Vm.IsBusy);
        Assert.False(items[1].IsSuggestingTestCases);
        Assert.Empty(f.Service.Tests);
        if (change is "connection" or "reset") Assert.Empty(f.Vm.Items);
    }

    [Fact]
    public async Task BulkSkipsAlreadySavedRoutinesAndDoesNotOverwriteMeasurementsWhenNoCaseIsAdded()
    {
        var f = await TwoRoutines();
        foreach (var item in f.Vm.Items) item.Cases[0].Parameters[0].SqlValue = "7";
        await f.Vm.TestAllAsync();
        var saved = f.Vm.Items[0];
        var remaining = f.Vm.Items[1];
        await RoutineWorkflowFake.ExecuteAsync(saved.PreviewCommand);
        await RoutineWorkflowFake.ExecuteAsync(saved.ApplyCommand);
        var report = remaining.Report;
        await f.Vm.SuggestAllTestCasesAsync();
        Assert.Equal((uint)2, Assert.Single(f.Service.Suggestions).Plan.Source.Routine.Oid);
        Assert.Same(report, remaining.Report);
        Assert.Single(remaining.Cases);
        Assert.Equal(2, f.Service.Tests.Count);
        Assert.Equal(1, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task ParameterlessRoutinesNeedNoSuggestionsAndRemainReadyForMeasurement()
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [];
        await f.Vm.ScanAsync();
        Assert.True(f.Vm.CanTestAll);
        Assert.False(f.Vm.CanSuggestAllTestCases);
        await f.Vm.SuggestAllTestCasesAsync();
        Assert.Empty(f.Service.Suggestions);
        Assert.Empty(f.Service.Tests);
    }

    [Fact]
    public async Task IncompleteUserCasesAreKeptAndStillMustBeCompletedBeforeMeasuringAllCases()
    {
        var f = await TwoRoutines();
        f.Vm.Items[0].Cases[0].Name = "Saját eset";
        await f.Vm.SuggestAllTestCasesAsync();
        Assert.Equal(2, f.Vm.Items[0].Cases.Count);
        Assert.False(f.Vm.Items[0].CanTest);
        Assert.Contains("hiányos", f.Vm.Items[0].Status);
        Assert.True(f.Vm.Items[1].CanTest);
        await f.Vm.TestAllAsync();
        Assert.Equal((uint)2, Assert.Single(f.Service.Tests).Plan.Source.Routine.Oid);
        Assert.Contains("1 rutin hiányos tesztesetek miatt kimaradt", f.Vm.Status);
    }

    [Fact]
    public async Task FullDefinitionSummaryCombinesEveryRewriteStepAcrossSelects()
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, []);
        var plan = Assert.Single(f.Vm.Items).Plan;
        var step = Assert.Single(plan.Changes).Suggestion;
        var combined = step with { RuleId = "COMBINED", AppliedSteps = [step, step] };
        plan = plan with { Changes = [plan.Changes[0] with { Suggestion = combined }, plan.Changes[0] with { Number = 2 }] };
        var item = new RoutineOptimizationItemViewModel(plan, _ => Task.CompletedTask, _ => Task.CompletedTask, () => { });
        var summary = Assert.Single(item.ChangeSummary);
        Assert.Equal(step.RuleId, summary.RuleId);
        Assert.Equal(3, summary.OccurrenceCount);
        Assert.False(string.IsNullOrWhiteSpace(summary.Change));
    }

    private static async Task<RoutineWorkspaceFixture> TwoRoutines()
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = [f.Catalog.Source, RoutineWorkflowFake.Source(2, "second")];
        await f.Vm.ScanAsync();
        return f;
    }
}
