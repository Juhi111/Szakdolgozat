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

public sealed class PreviewExperimentalIntegrationTests
{
    private const string Sql = "SELECT name FROM customers WHERE customer_id IN (42) AND lower(name) = 'adam';";
    private const string PlanJson = """[{"Plan":{"Node Type":"Seq Scan","Relation Name":"customers","Actual Rows":1,"Actual Loops":1,"Actual Total Time":10},"Execution Time":10}]""";

    [Fact]
    public async Task OptionalChoicesAreAvailableWithoutAnAutomaticRewriteAndNeedExplicitSelection()
    {
        using var f = await Fixture.CreateAsync("SELECT * FROM customers;");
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
        Assert.Equal(0, f.Explain.Calls);
        Assert.Equal(3, f.Vm.SelectedTabIndex);
    }

    [Fact]
    public async Task MeasurableAlternativesRemainAvailableButAreNotUsedAsTheOptionalBaseline()
    {
        using var f = await Fixture.CreateAsync("SELECT DISTINCT name FROM customers ORDER BY name LIMIT 10;");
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
        using var f = await Fixture.CreateAsync(Sql);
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
        Assert.Same(optional.Suggestion, f.Measurement.LastSuggestion);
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
        using var f = await Fixture.CreateAsync(Sql);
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
        Assert.Equal(0, f.Explain.Calls);
    }

    [Fact]
    public async Task OptionalCreationCannotJoinAnAlreadyRunningAutomaticMeasurement()
    {
        using var f = await Fixture.CreateAsync(Sql);
        f.Measurement.Block = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var panel = f.Vm.Experimental!;
        panel.Options.Single(option => option.Key == "case").IsSelected = true;
        panel.Create();
        Assert.Contains("Várd meg", panel.Status);
        Assert.DoesNotContain(f.Vm.SuggestionCards, card => card.Suggestion.IsExperimental);
        f.Measurement.Block.SetResult(f.Measurement.LastResult!);
        await running;
        Assert.Equal(1, f.Measurement.Calls);
        Assert.False(f.Measurement.LastSuggestion!.IsExperimental);
    }

    [Fact]
    public async Task AutomaticWorkflowDoesNotChooseOrMeasureOptionalRewrites()
    {
        using var f = await Fixture.CreateAsync("SELECT * FROM customers;");
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.True(f.Vm.Experimental!.HasOptions);
        Assert.All(f.Vm.Experimental.Options, option => Assert.False(option.IsSelected));
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(1, f.Explain.Calls);
    }

    [Fact]
    public async Task RepeatedCreationDoesNotDuplicateTheSameOptionalSql()
    {
        using var f = await Fixture.CreateAsync(Sql);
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

    private static void AssertRoutineWorkflowUntouched(Fixture fixture)
    {
        Assert.Empty(fixture.Vm.RoutineBatch.Items);
        Assert.Empty(fixture.RoutineService.Prepared);
        Assert.Empty(fixture.RoutineService.Tests);
        Assert.Equal(0, fixture.RoutineService.ApplyCalls);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "preview-optional", Guid.NewGuid().ToString("N"));
        public DatabaseSession Session { get; } = new();
        public Measurement Measurement { get; } = new();
        public Explain Explain { get; } = new();
        public RoutineWorkflowFake RoutineService { get; } = new();
        public QuickOptimizationViewModel Vm { get; private set; } = null!;
        public static async Task<Fixture> CreateAsync(string sql)
        {
            var f = new Fixture();
            var settings = new UserSettingsService(Path.Combine(f._directory, "settings.json"));
            await settings.SaveAsync(new() { SaveAnalysisHistory = false, HistoryDirectory = Path.Combine(f._directory, "history") });
            f.Session.Set(new() { Database = "test", Username = "tester" }, "");
            f.Vm = new(new FileDialogService(), new Reader(), f.Session, new Workflow(), new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()),
                f.Measurement, explainService: f.Explain, history: new QuickHistoryViewModel(settings), routineOptimization: f.RoutineService);
            f.Vm.SqlText = sql;
            return f;
        }
        public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
    }
    private sealed class Reader : ITextFileReader { public Task<string> ReadAsync(string path) => Task.FromResult(""); }
    private sealed class Workflow : IAnalysisWorkflowService
    {
        public SqlParseSummary ParseSql(string sql) => new PostgreSqlQueryService().ParseSummary(sql);
        public Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default) => Task.FromResult(new SqlDocumentAnalysis(ParseSql(sql), []));
        public Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default) => Task.FromResult<IReadOnlyList<PlanAnalysisFinding>>([]);
        public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null) => new PostgreSqlPlanService().ParsePlans(json, origin);
        public CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings) => new(pair, sqlFindings, planFindings);
        public Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default) => Task.CompletedTask;
        public IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result) => throw new InvalidOperationException("No metadata calls expected.");
    }
    private sealed class Explain : IDatabaseExplainService
    {
        public int Calls;
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) { Calls++; return Task.FromResult(PlanJson); }
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) { Calls++; return Task.FromResult(PlanJson); }
    }
    private sealed class Measurement : IQuickOptimizationMeasurementService
    {
        public int Calls;
        public SqlRewriteSuggestion? LastSuggestion;
        public SqlRewriteComparison? LastResult;
        public TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<SqlRewriteComparison>? Block;
        public Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password, int measurementPairs,
            IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastSuggestion = suggestion;
            var plan = new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan" });
            var original = new CombinedAnalysisResult(new(new() { StatementIndex = 1, StatementType = "SELECT" }, plan), [], []);
            LastResult = new(original, suggestion, plan, [], [])
            {
                Execution = new(new(suggestion.IsExperimental ? ResultCheckStatus.Different : ResultCheckStatus.MatchingRows, "", 1, suggestion.IsExperimental ? 2 : 1),
                    new QueryBenchmark([new(1, true, 10, 4), new(2, false, 11, 5), new(3, true, 12, 6)]), PlanJson, PlanJson, DateTimeOffset.UtcNow)
            };
            Entered.TrySetResult(true);
            return Block?.Task ?? Task.FromResult(LastResult);
        }
    }
    private static Task ExecuteAsync(ICommand command)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler? handler = null;
        handler = (_, _) => { if (!command.CanExecute(null)) return; command.CanExecuteChanged -= handler; completion.TrySetResult(); };
        command.CanExecuteChanged += handler;
        command.Execute(null);
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }
}
