using System.IO;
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

public sealed class PreviewWorkflowIntegrationTests
{
    private const string Sql = "SELECT customer_id FROM orders WHERE customer_id IN (42);";
    private const string PlanJson = """[{"Plan":{"Node Type":"Seq Scan","Relation Name":"orders","Actual Rows":1,"Actual Loops":1,"Actual Total Time":10},"Execution Time":10}]""";
    private static TaskCompletionSource<T> Reply<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task OneClickAnalyzesAndMeasuresEverySuggestedCard()
    {
        using var f = await Fixture.CreateAsync();
        f.Vm.SqlText = "SELECT DISTINCT customer_id FROM orders WHERE customer_id IN (42);";
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.NotEmpty(f.Vm.SuggestionCards);
        Assert.Equal(f.Vm.SuggestionCards.Count, f.Measurement.Calls);
        Assert.All(f.Vm.SuggestionCards, card => Assert.NotNull(card.Comparison));
        Assert.True(f.Vm.Plans.HasComparison);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
        Assert.Equal(1, f.Vm.SelectedTabIndex);
        Assert.False(f.Vm.IsRunningWorkflow);
        Assert.True(f.Vm.CanStartAnalysis);
    }

    [Fact]
    public async Task ResultsTabIsSelectedOnceAfterDeferredMeasurementCompletes()
    {
        using var f = await Fixture.CreateAsync();
        f.Measurement.Block = Reply<SqlRewriteComparison>();
        var selectedTabs = new List<int>();
        f.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(f.Vm.SelectedTabIndex)) selectedTabs.Add(f.Vm.SelectedTabIndex); };
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(f.Vm.IsRunningWorkflow);
        Assert.True(f.Vm.IsMeasuring);
        Assert.False(f.Vm.CanStartAnalysis);
        Assert.Equal(0, f.Vm.SelectedTabIndex);
        Assert.DoesNotContain(1, selectedTabs);
        f.Measurement.Complete();
        await running;
        Assert.Equal(new[] { 1 }, selectedTabs.Where(i => i == 1));
        Assert.True(f.Vm.Plans.HasComparison);
    }

    [Fact]
    public async Task CompletedWorkflowPreservesTheScreenChosenWhileMeasuring()
    {
        using var f = await Fixture.CreateAsync();
        f.Measurement.Block = Reply<SqlRewriteComparison>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        f.Vm.SelectedTabIndex = 3;
        f.Measurement.Complete();
        await running;
        Assert.Equal(3, f.Vm.SelectedTabIndex);
        Assert.True(f.Vm.Plans.HasComparison);
    }

    [Fact]
    public async Task NoSuggestionFetchesActualOriginalPlanAndNavigatesAfterCompletion()
    {
        using var f = await Fixture.CreateAsync();
        f.Vm.SqlText = "SELECT 42;";
        f.Vm.FetchActualPlan = false; // The one-click action still explicitly requests a measured plan.
        f.Explain.Block = Reply<string>();
        var navigations = new List<string>();
        f.Vm.NavigationRequested += navigations.Add;
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Explain.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Empty(navigations);
        Assert.True(f.Vm.IsFetchingPlan);
        f.Explain.Block.SetResult(PlanJson);
        await running;
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(1, f.Explain.ActualCalls);
        Assert.Equal(0, f.Explain.EstimatedCalls);
        Assert.Equal(PlanCaptureMode.Actual, f.Vm.Plans.Original!.Pair.Plan.Origin!.Mode);
        Assert.Equal(new[] { "plans" }, navigations);
    }

    [Fact]
    public async Task ClearDuringMeasurementDiscardsLateResultAndPreservesConnectionAndSavedHistory()
    {
        using var f = await Fixture.CreateAsync(autosave: true);
        f.Measurement.Block = Reply<SqlRewriteComparison>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var savedBeforeClear = await f.SavedIdsAsync();
        Assert.NotEmpty(savedBeforeClear);
        long connection = f.Session.Version;
        f.Vm.ClearWorkspace();
        string clearStatus = f.Vm.StatusMessage;
        Assert.True(f.Measurement.Cancellation.IsCancellationRequested);
        f.Measurement.Complete(); // Uncooperative service deliberately returns a stale result.
        await running;
        Assert.Equal("", f.Vm.SqlText);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Empty(f.Vm.Diagnostics.Items);
        Assert.False(f.Vm.Plans.HasPlan);
        Assert.Null(f.Vm.CaptureCurrent(true));
        Assert.Equal(0, f.Vm.InputSourceTabIndex);
        Assert.Equal(0, f.Vm.SelectedTabIndex);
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
        using var f = await Fixture.CreateAsync(autosave: true);
        f.Vm.SqlText = "SELECT 42;";
        if (stage == "analysis") f.Workflow.Block = Reply<SqlDocumentAnalysis>();
        else f.Explain.Block = Reply<string>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        if (stage == "analysis") await f.Workflow.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        else await f.Explain.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var savedBeforeClear = await f.SavedIdsAsync();
        f.Vm.ClearWorkspace();
        string clearStatus = f.Vm.StatusMessage;
        if (stage == "analysis") f.Workflow.Block!.SetResult(f.Workflow.Document("SELECT 42;"));
        else f.Explain.Block!.SetResult(PlanJson);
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
        using var f = await Fixture.CreateAsync();
        f.Measurement.Block = Reply<SqlRewriteComparison>();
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
        f.Measurement.Block = null;
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.True(f.Vm.Plans.HasComparison);
    }

    [Fact]
    public async Task SqlChangedDuringAnalysisIsNeverMeasured()
    {
        using var f = await Fixture.CreateAsync();
        f.Workflow.Block = Reply<SqlDocumentAnalysis>();
        var running = f.Vm.OptimizeAndMeasureAsync();
        await f.Workflow.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        f.Vm.SqlText = "SELECT 99;";
        f.Workflow.Block.SetResult(f.Workflow.Document(Sql));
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
        using var f = await Fixture.CreateAsync();
        f.Measurement.Block = Reply<SqlRewriteComparison>();
        var first = f.Vm.OptimizeAndMeasureAsync();
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        int analyses = f.Workflow.Calls;
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.Equal(analyses, f.Workflow.Calls);
        Assert.Equal(1, f.Measurement.Calls);
        Assert.True(f.Vm.IsRunningWorkflow);
        f.Measurement.Complete();
        await first;
        Assert.False(f.Vm.IsRunningWorkflow);
    }

    [Fact]
    public async Task FileLoadSelectsEditorAndShowsFilename()
    {
        using var f = await Fixture.CreateAsync();
        f.Reader.Text = "SELECT 123 AS loaded;";
        f.Vm.InputSourceTabIndex = 2;
        f.Vm.SelectedTabIndex = 1;
        await f.Vm.LoadSqlAsync(Path.Combine("queries", "example.sql"));
        Assert.Equal(f.Reader.Text, f.Vm.SqlText);
        Assert.Equal(0, f.Vm.InputSourceTabIndex);
        Assert.Equal(0, f.Vm.SelectedTabIndex);
        Assert.Contains("example.sql", f.Vm.StatusMessage);
        Assert.Equal(0, f.Workflow.Calls);
        Assert.Equal(0, f.Measurement.Calls);
    }

    [Fact]
    public async Task ClearDiscardsAFileLoadAlreadyInProgress()
    {
        using var f = await Fixture.CreateAsync();
        f.Reader.Block = Reply<string>();
        var loading = f.Vm.LoadSqlAsync("late.sql");
        f.Vm.ClearWorkspace();
        string status = f.Vm.StatusMessage;
        f.Reader.Block.SetResult("SELECT 9;");
        await loading;
        Assert.Equal("", f.Vm.SqlText);
        Assert.Equal(status, f.Vm.StatusMessage);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "preview-workflow", Guid.NewGuid().ToString("N"));
        public DatabaseSession Session { get; } = new();
        public Workflow Workflow { get; } = new();
        public Explain Explain { get; } = new();
        public Measurement Measurement { get; } = new();
        public Reader Reader { get; } = new();
        public QuickOptimizationViewModel Vm { get; private set; } = null!;
        public static async Task<Fixture> CreateAsync(bool autosave = false)
        {
            var f = new Fixture();
            var settings = new UserSettingsService(Path.Combine(f._directory, "settings.json"));
            await settings.SaveAsync(new() { HistoryDirectory = Path.Combine(f._directory, "history"), SaveAnalysisHistory = autosave, IncludeSourceFiles = true });
            f.Session.Set(new() { Database = "test", Username = "tester" }, "test-only-password");
            f.Vm = new(new FileDialogService(), f.Reader, f.Session, f.Workflow,
                new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), f.Measurement,
                explainService: f.Explain, history: new QuickHistoryViewModel(settings));
            f.Vm.SqlText = Sql;
            return f;
        }
        public async Task<Guid[]> SavedIdsAsync() => (await new AnalysisHistoryService().LoadAllAsync(Path.Combine(_directory, "history"))).Entries.Select(e => e.Entry.Id).OrderBy(id => id).ToArray();
        public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
    }
    private sealed class Reader : ITextFileReader
    {
        public string Text = Sql;
        public TaskCompletionSource<string>? Block;
        public Task<string> ReadAsync(string path) => Block?.Task ?? Task.FromResult(Text);
    }
    private sealed class Workflow : IAnalysisWorkflowService
    {
        public int Calls;
        public TaskCompletionSource<bool> Entered = Reply<bool>();
        public TaskCompletionSource<SqlDocumentAnalysis>? Block;
        public SqlParseSummary ParseSql(string sql) => new PostgreSqlQueryService().ParseSummary(sql);
        public SqlDocumentAnalysis Document(string sql) => new(ParseSql(sql), []);
        public Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default)
        {
            Calls++;
            Entered.TrySetResult(true);
            return Block?.Task ?? Task.FromResult(Document(sql));
        }
        public Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default) => Task.FromResult<IReadOnlyList<PlanAnalysisFinding>>([]);
        public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null) => new PostgreSqlPlanService().ParsePlans(json, origin);
        public CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings) => new(pair, sqlFindings, planFindings);
        public Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default) => Task.CompletedTask;
        public IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result) => throw new InvalidOperationException("No metadata calls expected.");
    }
    private sealed class Explain : IDatabaseExplainService
    {
        public int ActualCalls, EstimatedCalls;
        public TaskCompletionSource<bool> Entered = Reply<bool>();
        public TaskCompletionSource<string>? Block;
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        { ActualCalls++; Entered.TrySetResult(true); return Block?.Task ?? Task.FromResult(PlanJson); }
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        { EstimatedCalls++; Entered.TrySetResult(true); return Block?.Task ?? Task.FromResult(PlanJson); }
    }
    private sealed class Measurement : IQuickOptimizationMeasurementService
    {
        public int Calls;
        public CancellationToken Cancellation;
        public TaskCompletionSource<bool> Entered = Reply<bool>();
        public TaskCompletionSource<SqlRewriteComparison>? Block;
        private SqlRewriteComparison? _result;
        public Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password, int measurementPairs,
            IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++; Cancellation = cancellationToken;
            var originalPlan = new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan", RelationName = "orders" });
            var suggestedPlan = new ExecutionPlan(1, new PlanNode { NodeType = "Index Scan", RelationName = "orders" });
            var original = new CombinedAnalysisResult(new(new() { StatementIndex = 1, StatementType = "SELECT" }, originalPlan), [], []);
            _result = new(original, suggestion, suggestedPlan, [], [])
            {
                Execution = new(new(ResultCheckStatus.MatchingRows, "Azonos eredmény", 1, 1),
                    new QueryBenchmark([new(1, true, 10, 4), new(2, false, 11, 5), new(3, true, 12, 6)]), "", "", DateTimeOffset.UtcNow)
            };
            Entered.TrySetResult(true);
            return Block?.Task ?? Task.FromResult(_result);
        }
        public void Complete() => Block!.SetResult(_result!);
    }
}
