using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;
using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    [Theory]
    [InlineData("history")]
    [InlineData("sql")]
    [InlineData("cancel")]
    [InlineData("clear")]
    [InlineData("offline")]
    public async Task LateRoutinePlansCannotReplaceChangedWorkspaceOrCreateHistory(string action)
    {
        using var f = await RoutineFixture.CreateAsync(autosave: true);
        await f.OpenAndMeasureAsync();
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        var row = Assert.Single(item.TestResults);
        var originalSql = Assert.Single(item.Report!.Cases).OriginalSql;
        var pending = new TaskCompletionSource<SqlDocumentAnalysis>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Workflow.SqlReply = pending;
        var running = ExecuteAsync(row.OpenPlansCommand);
        var token = f.Workflow.SqlCancellation;
        Assert.False(running.IsCompleted);
        var navigations = new List<Screen>();
        f.Vm.NavigationRequested += navigations.Add;

        switch (action)
        {
            case "history": f.Vm.OpenHistory(Snapshot()); break;
            case "sql": f.Vm.SqlText = "SELECT 2;"; break;
            case "cancel": f.Vm.CancelAll(); break;
            case "clear": f.Vm.ClearWorkspace(); break;
            case "offline":
                await f.Vm.Offline.LoadJsonAsync("offline.json");
                await f.Vm.Offline.AnalyzeAsync();
                break;
        }
        var visible = f.Vm.Plans.Original;
        var status = f.Vm.StatusMessage;
        var screen = f.Vm.SelectedScreen;
        var saved = (await f.SavedAsync()).Select(entry => entry.Entry.Id).ToArray();
        navigations.Clear();
        pending.SetResult(f.Workflow.Document(originalSql));
        await running;

        Assert.True(token.IsCancellationRequested);
        Assert.Same(visible, f.Vm.Plans.Original);
        Assert.Equal(status, f.Vm.StatusMessage);
        Assert.Equal(screen, f.Vm.SelectedScreen);
        Assert.Empty(navigations);
        Assert.Equal(saved, (await f.SavedAsync()).Select(entry => entry.Entry.Id).ToArray());
    }

    [Fact]
    public async Task SupersededRoutinePlanFailureDoesNotReplaceNewerPlanOrStatus()
    {
        using var f = await RoutineFixture.CreateAsync(autosave: true);
        await f.OpenAndMeasureAsync();
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        var result = Assert.Single(item.Report!.Cases);
        var change = Assert.Single(item.Plan.Changes);
        var pending = new TaskCompletionSource<SqlDocumentAnalysis>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Workflow.SqlReply = pending;
        var first = f.Vm.RoutineBatch.PlansRequested!(change, result);
        var firstToken = f.Workflow.SqlCancellation;
        var navigations = new List<Screen>();
        f.Vm.NavigationRequested += navigations.Add;

        f.Workflow.SqlReply = null;
        await f.Vm.RoutineBatch.PlansRequested(change, result);
        var latest = f.Vm.Plans.Comparison;
        var status = f.Vm.StatusMessage;
        Assert.NotNull(latest);
        pending.SetException(new FormatException("The older plan cannot be parsed."));
        await first;

        Assert.True(firstToken.IsCancellationRequested);
        Assert.Same(latest, f.Vm.Plans.Comparison);
        Assert.Equal(status, f.Vm.StatusMessage);
        Assert.Equal(Screen.Plans, Assert.Single(navigations));
        Assert.Single(await f.SavedAsync());
    }

    [Fact]
    public async Task CompletedRoutinePlanKeepsTheTabChosenWhileParsing()
    {
        using var f = await RoutineFixture.CreateAsync();
        await f.OpenAndMeasureAsync();
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        var row = Assert.Single(item.TestResults);
        var pending = new TaskCompletionSource<SqlDocumentAnalysis>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Workflow.SqlReply = pending;
        var running = ExecuteAsync(row.OpenPlansCommand);
        var navigations = new List<Screen>();
        f.Vm.NavigationRequested += navigations.Add;
        f.Vm.SelectedScreen = Screen.Details;
        f.Workflow.SqlReply = null;
        pending.SetResult(f.Workflow.Document(Assert.Single(item.Report!.Cases).OriginalSql));
        await running;

        Assert.True(f.Vm.Plans.HasComparison);
        Assert.Equal(Screen.Details, f.Vm.SelectedScreen);
        Assert.Empty(navigations);
    }
}
