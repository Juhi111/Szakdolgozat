using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using System.IO;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    private const string ExperimentalSql = "SELECT name FROM customers WHERE customer_id IN (42) AND lower(name) = 'adam';";
    private const string ExperimentalPlanJson = """[{"Plan":{"Node Type":"Seq Scan","Relation Name":"customers","Actual Rows":1,"Actual Loops":1,"Actual Total Time":10},"Execution Time":10}]""";

    [Fact]
    public async Task OptionalChoicesAreAvailableWithoutAnAutomaticRewriteAndNeedExplicitSelection()
    {
        using var f = await ExperimentalFixture.CreateAsync("SELECT * FROM customers;");
        await ExecuteAsync(f.Vm.OptimizeCommand);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.True(f.Vm.HasExperimental);
        var panel = Assert.IsType<ExperimentalRewriteViewModel>(f.Vm.Experimental);
        Assert.All(panel.Options, option => Assert.False(option.IsSelected));
        panel.Create();
        Assert.Contains("Válassz", panel.Status);
        Assert.Empty(f.Vm.SuggestionCards);
        var columns = Assert.Single(panel.Options, option => option.Key == "columns");
        columns.IsSelected = true;
        columns.Columns = "id, name";
        panel.Create();
        var card = Assert.Single(f.Vm.SuggestionCards);
        Assert.True(card.Suggestion.IsExperimental);
        Assert.Null(card.Suggestion.ExperimentalBase);
        Assert.Contains("SELECT id, name", card.Suggestion.SuggestedSql);
        AssertRoutineWorkflowUntouched(f);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
        Assert.Equal(Screen.Suggestions, f.Vm.SelectedScreen);
    }

    [Fact]
    public async Task MeasurableAlternativesRemainAvailableButAreNotUsedAsTheOptionalBaseline()
    {
        using var f = await ExperimentalFixture.CreateAsync("SELECT DISTINCT name FROM customers ORDER BY name LIMIT 10;");
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var alternative = Assert.Single(f.Vm.SuggestionCards);
        Assert.True(alternative.Suggestion.IsAlternative);
        var panel = f.Vm.Experimental!;
        panel.Options.Single(option => option.Key == "distinct").IsSelected = true;
        panel.Create();
        Assert.Same(alternative, f.Vm.SuggestionCards[0]);
        var optional = Assert.Single(f.Vm.SuggestionCards.Where(card => card.Suggestion.IsExperimental));
        Assert.Null(optional.Suggestion.ExperimentalBase);
        Assert.DoesNotContain("MATERIALIZED", optional.Suggestion.SuggestedSql);
        Assert.DoesNotContain("row_number", optional.Suggestion.SuggestedSql);
        Assert.Equal(0, f.Measurement.Calls);
    }

    [Fact]
    public async Task CreatingOptionalVariantKeepsMeasuredCardsAndOnlyMeasuresOnExplicitRequest()
    {
        using var f = await ExperimentalFixture.CreateAsync(ExperimentalSql);
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var automatic = Assert.Single(f.Vm.SuggestionCards);
        await ExecuteAsync(automatic.MeasureCommand);
        var measured = automatic.Comparison;
        var panel = f.Vm.Experimental!;
        panel.Options.Single(option => option.Key == "case").IsSelected = true;
        panel.Create();
        Assert.Equal(2, f.Vm.SuggestionCards.Count);
        Assert.Same(automatic, f.Vm.SuggestionCards[0]);
        Assert.Same(measured, automatic.Comparison);
        var optional = f.Vm.SuggestionCards[1];
        Assert.True(optional.Suggestion.IsExperimental);
        Assert.Same(automatic.Suggestion, optional.Suggestion.ExperimentalBase);
        Assert.Contains("customer_id = 42", optional.Suggestion.SuggestedSql);
        Assert.DoesNotContain("lower(", optional.Suggestion.SuggestedSql);
        Assert.Null(optional.Comparison);
        Assert.Equal(1, f.Measurement.Calls);
        await ExecuteAsync(optional.MeasureCommand);
        Assert.Equal(2, f.Measurement.Calls);
        Assert.Same(optional.Suggestion, f.Measurement.Last?.Suggestion);
        Assert.Contains("eltérnek", optional.VerificationSummary);
        AssertRoutineWorkflowUntouched(f);
        Assert.Same(measured, automatic.Comparison);
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("connection")]
    [InlineData("clear")]
    public async Task OldOptionalPanelCannotPublishAfterItsContextChanges(string change)
    {
        using var f = await ExperimentalFixture.CreateAsync(ExperimentalSql);
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var oldPanel = f.Vm.Experimental!;
        oldPanel.Options.Single(option => option.Key == "case").IsSelected = true;
        if (change == "sql") f.Vm.SqlText = "SELECT 1;";
        else if (change == "clear") f.Vm.ClearWorkspace();
        else { f.Session.Set(new() { Database = "other", Username = "tester" }, ""); f.Vm.RefreshConnectionStatus(); }
        Assert.False(f.Vm.HasExperimental);
        oldPanel.Create();
        Assert.Contains("megváltozott", oldPanel.Status);
        Assert.DoesNotContain(f.Vm.SuggestionCards, card => card.Suggestion.IsExperimental);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
    }

    [Fact]
    public async Task OptionalCreationCannotJoinAnAlreadyRunningAutomaticMeasurement()
    {
        using var f = await ExperimentalFixture.CreateAsync(ExperimentalSql);
        f.Measurement.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var panel = f.Vm.Experimental!;
        panel.Options.Single(option => option.Key == "case").IsSelected = true;
        panel.Create();
        Assert.Contains("Várd meg", panel.Status);
        Assert.DoesNotContain(f.Vm.SuggestionCards, card => card.Suggestion.IsExperimental);
        f.Measurement.Reply.SetResult(f.Measurement.Last!);
        await running;
        Assert.Equal(1, f.Measurement.Calls);
        Assert.False(f.Measurement.Last!.Suggestion.IsExperimental);
    }

    [Fact]
    public async Task AutomaticWorkflowDoesNotChooseOrMeasureOptionalRewrites()
    {
        using var f = await ExperimentalFixture.CreateAsync("SELECT * FROM customers;");
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.True(f.Vm.Experimental!.HasOptions);
        Assert.All(f.Vm.Experimental.Options, option => Assert.False(option.IsSelected));
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(1, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
    }

    [Fact]
    public async Task RepeatedCreationDoesNotDuplicateTheSameOptionalSql()
    {
        using var f = await ExperimentalFixture.CreateAsync(ExperimentalSql);
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var panel = f.Vm.Experimental!;
        panel.Options.Single(option => option.Key == "case").IsSelected = true;
        panel.Create();
        panel.Create();
        Assert.Single(f.Vm.SuggestionCards.Where(card => card.Suggestion.IsExperimental));
        Assert.Contains("már szerepel", panel.Status);
    }

    [Fact]
    public void SqlSuggestionCardsHaveNoRoutineWriteEntryPoint()
    {
        var cardType = typeof(QuickOptimizationSuggestionViewModel);
        Assert.DoesNotContain(cardType.GetConstructors().SelectMany(constructor => constructor.GetParameters()),
            parameter => parameter.ParameterType == typeof(RoutineUpdateRequest));
        Assert.Equal(new[] { "CancelCommand", "MeasureCommand", "SaveSqlCommand" }, cardType.GetProperties()
            .Where(property => typeof(ICommand).IsAssignableFrom(property.PropertyType))
            .Select(property => property.Name).OrderBy(name => name));
        Assert.DoesNotContain(typeof(QuickOptimizationViewModel).GetConstructors().SelectMany(constructor => constructor.GetParameters()),
            parameter => parameter.ParameterType == typeof(IRoutineUpdateService));
    }

    private static void AssertRoutineWorkflowUntouched(ExperimentalFixture fixture)
    {
        Assert.Empty(fixture.Vm.RoutineBatch.Items);
        Assert.Empty(fixture.RoutineService.Prepared);
        Assert.Empty(fixture.RoutineService.Tests);
        Assert.Equal(0, fixture.RoutineService.ApplyCalls);
    }

    private sealed class ExperimentalFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "preview-optional", Guid.NewGuid().ToString("N"));
        public DatabaseSession Session { get; } = new();
        public Measurement Measurement { get; } = new(ExperimentalComparison);
        public Explain Explain { get; } = new(ExperimentalPlanJson);
        public RoutineWorkflowFake RoutineService { get; } = new();
        public QuickOptimizationViewModel Vm { get; private set; } = null!;
        public static async Task<ExperimentalFixture> CreateAsync(string sql)
        {
            var f = new ExperimentalFixture();
            var settings = new UserSettingsService(Path.Combine(f._directory, "settings.json"));
            await settings.SaveAsync(new() { SaveAnalysisHistory = false, HistoryDirectory = Path.Combine(f._directory, "history") });
            f.Session.Set(new() { Database = "test", Username = "tester" }, "");
            f.Vm = new(new FileDialogService(), new Reader { Text = "" }, f.Session, new Workflow(false), new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()),
                f.Measurement, explainService: f.Explain, history: new QuickHistoryViewModel(settings), routineOptimization: f.RoutineService);
            f.Vm.SqlText = sql;
            return f;
        }
        public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
    }
    private static SqlRewriteComparison ExperimentalComparison(SqlRewriteSuggestion suggestion)
    {
        var plan = new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan" });
        var original = new CombinedAnalysisResult(new(new() { StatementIndex = 1, StatementType = "SELECT" }, plan), [], []);
        return new(original, suggestion, plan, [], [], new() { StatementIndex = 1 })
        {
            Execution = new(new(suggestion.IsExperimental ? ResultCheckStatus.Different : ResultCheckStatus.MatchingRows, "", 1, suggestion.IsExperimental ? 2 : 1),
                DefaultBenchmark(), ExperimentalPlanJson, ExperimentalPlanJson, DateTimeOffset.UtcNow)
        };
    }
}
