using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Interfaces;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    private const string WorkflowPlanJson = """[{"Plan":{"Node Type":"Seq Scan","Relation Name":"orders","Actual Rows":1,"Actual Loops":1,"Actual Total Time":10},"Execution Time":10}]""";
    private static TaskCompletionSource<T> Reply<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task ViewingComparisonPublishesTheSuggestedQueryStructure()
    {
        using var f = await Fixture.CreateAsync();
        var parser = new SqlPlanVisualizer.Infrastructure.PostgreSql.PostgreSqlQueryService();
        const string before = "SELECT DISTINCT id FROM orders";
        const string after = "SELECT id FROM orders";
        var originalStatement = parser.ParseSummary(before).Statements[0];
        var suggestedStatement = parser.ParseSummary(after).Statements[0];
        var originalPlan = new ExecutionPlan(1, new PlanNode { NodeType = "Aggregate" });
        var suggestedPlan = new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan" });
        var original = new CombinedAnalysisResult(new(originalStatement, originalPlan), [], []);
        var suggestion = new SqlRewriteSuggestion
        {
            RuleId = "test",
            Title = "test",
            OriginalSql = before,
            SuggestedSql = after,
            Explanation = "",
            Preconditions = ""
        };
        f.Vm.ViewComparison(new(original, suggestion, suggestedPlan, [], [], suggestedStatement));
        Assert.Same(originalStatement, f.Vm.Plans.Original!.Pair.Statement);
        Assert.Same(suggestedStatement, f.Vm.Plans.Suggested!.Pair.Statement);
        Assert.False(f.Vm.Plans.Suggested.Pair.Statement.TopLevelQuery!.HasDistinct);
        Assert.Equal(0, f.Measurement.Calls);
    }

    [Fact]
    public async Task OneClickAnalyzesAndMeasuresEverySuggestedCard()
    {
        using var f = await Fixture.CreateAsync(workflowMode: true);
        f.Vm.SqlText = "SELECT DISTINCT customer_id FROM orders WHERE customer_id IN (42);";
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.NotEmpty(f.Vm.SuggestionCards);
        Assert.Equal(f.Vm.SuggestionCards.Count, f.Measurement.Calls);
        Assert.All(f.Vm.SuggestionCards, card => Assert.NotNull(card.Comparison));
        Assert.True(f.Vm.Plans.HasComparison);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
        Assert.Equal(Screen.Results, f.Vm.SelectedScreen);
        Assert.False(f.Vm.IsRunningWorkflow);
        Assert.True(f.Vm.CanStartAnalysis);
    }

    [Fact]
    public async Task ResultsTabIsSelectedOnceAfterDeferredMeasurementCompletes()
    {
        using var f = await Fixture.CreateAsync(workflowMode: true);
        f.Measurement.Reply = Reply<SqlRewriteComparison>();
        var selectedTabs = new List<Screen>();
        f.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(f.Vm.SelectedScreen)) selectedTabs.Add(f.Vm.SelectedScreen); };
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(f.Vm.IsRunningWorkflow);
        Assert.True(f.Vm.IsMeasuring);
        Assert.False(f.Vm.CanStartAnalysis);
        Assert.Equal(Screen.Input, f.Vm.SelectedScreen);
        Assert.DoesNotContain(Screen.Results, selectedTabs);
        f.Measurement.Complete();
        await running;
        Assert.Equal(new[] { Screen.Results }, selectedTabs.Where(i => i == Screen.Results));
        Assert.True(f.Vm.Plans.HasComparison);
    }

    [Fact]
    public async Task CompletedWorkflowPreservesTheScreenChosenWhileMeasuring()
    {
        using var f = await Fixture.CreateAsync(workflowMode: true);
        f.Measurement.Reply = Reply<SqlRewriteComparison>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        f.Vm.SelectedScreen = Screen.Suggestions;
        f.Measurement.Complete();
        await running;
        Assert.Equal(Screen.Suggestions, f.Vm.SelectedScreen);
        Assert.True(f.Vm.Plans.HasComparison);
    }

    [Fact]
    public async Task NoSuggestionFetchesActualOriginalPlanAndNavigatesAfterCompletion()
    {
        using var f = await Fixture.CreateAsync(workflowMode: true);
        f.Vm.SqlText = "SELECT 42;";
        f.Explain.Reply = Reply<string>();
        var navigations = new List<Screen>();
        f.Vm.NavigationRequested += navigations.Add;
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Explain.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Empty(navigations);
        Assert.True(f.Vm.IsFetchingPlan);
        f.Explain.Reply.SetResult(WorkflowPlanJson);
        await running;
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(1, f.Explain.ActualCalls);
        Assert.Equal(0, f.Explain.EstimatedCalls);
        Assert.Equal(PlanCaptureMode.Actual, f.Vm.Plans.Original!.Pair.Plan.Origin!.Mode);
        Assert.Equal(new[] { Screen.Plans }, navigations);
    }

    [Fact]
    public async Task ClearDuringMeasurementDiscardsLateResultAndPreservesConnectionAndSavedHistory()
    {
        using var f = await Fixture.CreateAsync(autosave: true, workflowMode: true);
        f.Measurement.Reply = Reply<SqlRewriteComparison>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var savedBeforeClear = await f.SavedIdsAsync();
        Assert.NotEmpty(savedBeforeClear);
        long connection = f.Session.Version;
        f.Vm.ClearWorkspace();
        string clearStatus = f.Vm.StatusMessage;
        Assert.True(f.Measurement.Cancellation.IsCancellationRequested);
        f.Measurement.Complete(); // A tesztszolgáltatás szándékosan elavult eredménnyel tér vissza.
        await running;
        Assert.Equal("", f.Vm.SqlText);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Empty(f.Vm.Diagnostics.Items);
        Assert.False(f.Vm.Plans.HasPlan);
        Assert.Null(f.Vm.CaptureCurrent(true));
        Assert.Equal(0, f.Vm.InputSourceTabIndex);
        Assert.Equal(Screen.Input, f.Vm.SelectedScreen);
        Assert.Equal(clearStatus, f.Vm.StatusMessage);
        Assert.True(f.Session.HasConfiguration);
        Assert.Equal(connection, f.Session.Version);
        Assert.Equal(savedBeforeClear, await f.SavedIdsAsync());
        Assert.False(f.Vm.IsRunningWorkflow);
    }

    [Theory]
    [InlineData("analysis")]
    [InlineData("plan")]
    public async Task ClearDiscardsLateAnalysisOrActualPlan(string stage)
    {
        using var f = await Fixture.CreateAsync(autosave: true, workflowMode: true);
        f.Vm.SqlText = "SELECT 42;";
        if (stage == "analysis") f.Workflow.SqlReply = Reply<SqlDocumentAnalysis>();
        else f.Explain.Reply = Reply<string>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        if (stage == "analysis") await f.Workflow.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        else await f.Explain.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var savedBeforeClear = await f.SavedIdsAsync();
        f.Vm.ClearWorkspace();
        string clearStatus = f.Vm.StatusMessage;
        if (stage == "analysis") f.Workflow.SqlReply!.SetResult(f.Workflow.Document("SELECT 42;"));
        else f.Explain.Reply!.SetResult(WorkflowPlanJson);
        await running;
        Assert.Equal("", f.Vm.SqlText);
        Assert.Null(f.Vm.CaptureCurrent(true));
        Assert.False(f.Vm.Plans.HasPlan);
        Assert.Empty(f.Vm.Diagnostics.Items);
        Assert.Equal(clearStatus, f.Vm.StatusMessage);
        Assert.Equal(savedBeforeClear, await f.SavedIdsAsync());
    }

    [Fact]
    public async Task CancelAllKeepsInputButRejectsLateMeasurement()
    {
        using var f = await Fixture.CreateAsync(workflowMode: true);
        f.Measurement.Reply = Reply<SqlRewriteComparison>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        f.Vm.CancelAll();
        Assert.True(f.Measurement.Cancellation.IsCancellationRequested);
        f.Measurement.Complete();
        await running;
        Assert.Equal(Sql, f.Vm.SqlText);
        Assert.Null(Assert.Single(f.Vm.SuggestionCards).Comparison);
        Assert.False(f.Vm.Plans.HasPlan);
        Assert.False(f.Vm.IsRunningWorkflow);
        Assert.True(f.Vm.CanStartAnalysis);
        f.Measurement.Reply = null;
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.True(f.Vm.Plans.HasComparison);
    }

    [Fact]
    public async Task SqlChangedDuringAnalysisIsNeverMeasured()
    {
        using var f = await Fixture.CreateAsync(workflowMode: true);
        f.Workflow.SqlReply = Reply<SqlDocumentAnalysis>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Workflow.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        f.Vm.SqlText = "SELECT 99;";
        f.Workflow.SqlReply.SetResult(f.Workflow.Document(Sql));
        await running;
        Assert.Equal("SELECT 99;", f.Vm.SqlText);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
        Assert.False(f.Vm.IsRunningWorkflow);
    }

    [Fact]
    public async Task SecondRunWhileBusyDoesNotStartAnotherAnalysisOrMeasurement()
    {
        using var f = await Fixture.CreateAsync(workflowMode: true);
        f.Measurement.Reply = Reply<SqlRewriteComparison>();
        var first = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        int analyses = f.Workflow.SqlCalls;
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.Equal(analyses, f.Workflow.SqlCalls);
        Assert.Equal(1, f.Measurement.Calls);
        Assert.True(f.Vm.IsRunningWorkflow);
        f.Measurement.Complete();
        await first;
        Assert.False(f.Vm.IsRunningWorkflow);
    }

    [Fact]
    public async Task ClearDiscardsAFileLoadAlreadyInProgress()
    {
        using var f = await Fixture.CreateAsync(workflowMode: true);
        f.Reader.Reply = Reply<string>();
        var loading = f.Vm.LoadSqlAsync("late.sql");
        f.Vm.ClearWorkspace();
        string status = f.Vm.StatusMessage;
        f.Reader.Reply.SetResult("SELECT 9;");
        await loading;
        Assert.Equal("", f.Vm.SqlText);
        Assert.Equal(status, f.Vm.StatusMessage);
    }

}
