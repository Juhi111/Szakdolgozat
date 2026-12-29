using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using System.IO;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    private const string Sql = "SELECT customer_id FROM orders WHERE customer_id IN (42);";
    private const string PlanJson = """
        [{"Plan":{"Node Type":"Append","Total Cost":20,"Plan Rows":2,"Plans":[
          {"Node Type":"Seq Scan","Relation Name":"first_table","Total Cost":10,"Plan Rows":1},
          {"Node Type":"Seq Scan","Relation Name":"second_table","Total Cost":10,"Plan Rows":1}]}}]
        """;

    [Fact]
    public async Task SqlSuggestionsOpenTheirOwnTabWithoutExecutingTheQuery()
    {
        using var fixture = await Fixture.CreateAsync();
        await ExecuteAsync(fixture.Vm.OptimizeCommand);
        Assert.NotEmpty(fixture.Vm.SuggestionCards);
        Assert.Equal(Screen.Suggestions, fixture.Vm.SelectedScreen);
        Assert.Equal(0, fixture.Measurement.Calls);
        Assert.Equal(0, fixture.Explain.ActualCalls + fixture.Explain.EstimatedCalls);
        Assert.Equal(0, fixture.Workflow.EnrichmentCalls);
    }

    [Fact]
    public async Task CompletedSuggestionAnalysisKeepsTheTabChosenWhileWaiting()
    {
        using var fixture = await Fixture.CreateAsync();
        fixture.Workflow.SqlReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = ExecuteAsync(fixture.Vm.OptimizeCommand);
        Assert.Equal(1, fixture.Workflow.SqlCalls);
        fixture.Vm.SelectedScreen = Screen.Details;
        fixture.Workflow.SqlReply.SetResult(new(fixture.Workflow.ParseSql(Sql), []));
        await running;
        Assert.NotEmpty(fixture.Vm.SuggestionCards);
        Assert.Equal(Screen.Details, fixture.Vm.SelectedScreen);
    }

    [Fact]
    public async Task CompletedPlanFetchKeepsTheTabChosenWhileWaiting()
    {
        using var fixture = await Fixture.CreateAsync();
        fixture.Explain.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var navigations = new List<Screen>();
        fixture.Vm.NavigationRequested += navigations.Add;
        var running = fixture.Vm.FetchPlanAsync();
        Assert.True(fixture.Vm.IsFetchingPlan);
        fixture.Vm.SelectedScreen = Screen.Suggestions;
        fixture.Explain.Reply.SetResult(PlanJson);
        await running;
        Assert.True(fixture.Vm.Plans.HasPlan);
        Assert.Equal(Screen.Suggestions, fixture.Vm.SelectedScreen);
        Assert.Empty(navigations);
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("connection")]
    public async Task ChangedInputDiscardsLatePlanAndDoesNotSave(string change)
    {
        using var fixture = await Fixture.CreateAsync(autosave: true);
        fixture.Explain.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetching = fixture.Vm.FetchPlanAsync();
        Assert.True(fixture.Vm.IsFetchingPlan);
        if (change == "sql") fixture.Vm.SqlText = "SELECT 1;";
        else { fixture.Session.Set(new() { Database = "other", Username = "test" }, ""); fixture.Vm.RefreshConnectionStatus(); }
        fixture.Explain.Reply.SetResult(PlanJson); // A tesztszolgáltatás szándékosan figyelmen kívül hagyja a megszakítást.
        await fetching;
        Assert.False(fixture.Vm.Plans.HasPlan);
        Assert.Empty(fixture.Vm.Diagnostics.Items);
        Assert.Empty(await fixture.SavedAsync());
        Assert.False(fixture.Vm.IsFetchingPlan);
    }

    [Fact]
    public async Task SuccessfulPlanPublishesDiagnosticsAndFocusesExactChildNode()
    {
        using var fixture = await Fixture.CreateAsync();
        Screen? destination = null;
        fixture.Vm.NavigationRequested += value => destination = value;
        await fixture.Vm.FetchPlanAsync();
        var result = fixture.Vm.Plans.Original!;
        Assert.NotNull(result);
        Assert.Equal(PlanSourceKind.Database, result.Pair.Plan.Origin!.Source);
        Assert.Equal(PlanCaptureMode.Actual, result.Pair.Plan.Origin.Mode);
        Assert.Equal(0, fixture.Explain.EstimatedCalls);
        Assert.Equal(1, fixture.Explain.ActualCalls);
        Assert.Contains(fixture.Vm.Diagnostics.Items, item => item.Category == "SQL");
        Assert.Contains(fixture.Vm.Diagnostics.Items, item => item.Category == "Összekapcsolt");
        var item = Assert.Single(fixture.Vm.Diagnostics.Items.Where(item => item.Category == "Terv"));
        await ExecuteAsync(item.ShowNodeCommand);
        Assert.Same(result.Pair.Plan.Root.Children[1], fixture.Vm.Plans.SelectedNode);
        Assert.Same(result, fixture.Vm.Plans.SelectedResult);
        Assert.Equal(Screen.Plans, destination);
        fixture.Vm.SqlText = "SELECT 2;";
        Assert.False(fixture.Vm.Plans.HasPlan);
        Assert.Empty(fixture.Vm.Diagnostics.Items);
        await ExecuteAsync(item.ShowNodeCommand);
        Assert.Null(fixture.Vm.Plans.SelectedNode);
    }

    [Fact]
    public async Task SqlAnalysisAndPlanEachAutosaveOnceWithCorrectSnapshotKind()
    {
        using var fixture = await Fixture.CreateAsync(autosave: true);
        await ExecuteAsync(fixture.Vm.OptimizeCommand);
        var sqlEntry = Assert.Single(await fixture.SavedAsync()).Entry;
        Assert.True(sqlEntry.IsSqlOnly);
        Assert.Equal(Sql, sqlEntry.SqlText);
        Assert.Null(sqlEntry.Plan);
        await fixture.Vm.FetchPlanAsync();
        var entries = await fixture.SavedAsync();
        Assert.Equal(2, entries.Count);
        var planEntry = Assert.Single(entries.Where(item => !item.Entry.IsSqlOnly)).Entry;
        Assert.NotNull(planEntry.Plan);
        Assert.Equal(Sql, planEntry.SqlText);
        Assert.Equal(2, planEntry.Plan.Root.Children.Count);
        Assert.NotEmpty(planEntry.PlanFindings);
    }

    [Fact]
    public async Task MeasurementAutosavesOnceButViewingComparisonAndTabsDoesNot()
    {
        using var fixture = await Fixture.CreateAsync(autosave: true);
        await ExecuteAsync(fixture.Vm.OptimizeCommand);
        var card = Assert.Single(fixture.Vm.SuggestionCards);
        await ExecuteAsync(card.MeasureCommand);
        Assert.Equal(1, fixture.Measurement.Calls);
        var entries = await fixture.SavedAsync();
        Assert.Equal(2, entries.Count);
        var saved = Assert.Single(entries.Where(item => item.Entry.Comparison is not null)).Entry;
        Assert.Equal(3, saved.Comparison!.Samples.Count);
        Assert.Equal(card.Suggestion.SuggestedSql, saved.Comparison.Suggested.SqlText);
        int sqlCalls = fixture.Workflow.SqlCalls, enrichmentCalls = fixture.Workflow.EnrichmentCalls;
        int planCalls = fixture.Explain.ActualCalls + fixture.Explain.EstimatedCalls;
        foreach (var screen in Enum.GetValues<Screen>()) fixture.Vm.SelectedScreen = screen;
        fixture.Vm.ViewComparison(fixture.Measurement.Last!);
        fixture.Vm.OpenHistory(saved);
        Assert.Equal(2, (await fixture.SavedAsync()).Count);
        Assert.Equal(1, fixture.Measurement.Calls);
        Assert.Equal(sqlCalls, fixture.Workflow.SqlCalls);
        Assert.Equal(enrichmentCalls, fixture.Workflow.EnrichmentCalls);
        Assert.Equal(planCalls, fixture.Explain.ActualCalls + fixture.Explain.EstimatedCalls);
    }

    [Fact]
    public async Task OpeningHistoryPreservesTheEditorAndConnectionChangesButNewSqlClearsTheDisplayedSnapshot()
    {
        using var fixture = await Fixture.CreateAsync(autosave: true);
        var entry = Snapshot();
        int sqlCalls = fixture.Workflow.SqlCalls, databaseCalls = fixture.Workflow.EnrichmentCalls;
        fixture.Vm.OpenHistory(entry);
        Assert.Equal(Sql, fixture.Vm.SqlText);
        Assert.True(fixture.Vm.Plans.IsHistory);
        Assert.Equal(sqlCalls, fixture.Workflow.SqlCalls);
        Assert.Equal(databaseCalls, fixture.Workflow.EnrichmentCalls);
        Assert.Equal(0, fixture.Explain.EstimatedCalls);
        fixture.Session.Clear(); fixture.Vm.RefreshConnectionStatus();
        Assert.True(fixture.Vm.Plans.IsHistory);
        Assert.True(fixture.Vm.Plans.HasPlan);
        Assert.NotEmpty(fixture.Vm.Diagnostics.Items);
        fixture.Vm.SqlText = "SELECT 77;";
        Assert.False(fixture.Vm.Plans.HasPlan);
        Assert.Empty(fixture.Vm.Diagnostics.Items);
        Assert.Null(fixture.Vm.CaptureCurrent(true));
        Assert.Empty(await fixture.SavedAsync());
    }

    [Fact]
    public async Task OpeningHistoryCancelsPendingLivePlanAndKeepsSnapshotVisible()
    {
        using var fixture = await Fixture.CreateAsync(autosave: true);
        fixture.Explain.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetching = fixture.Vm.FetchPlanAsync();
        fixture.Vm.OpenHistory(Snapshot());
        var opened = fixture.Vm.Plans.Original;
        fixture.Explain.Reply.SetResult(PlanJson);
        await fetching;
        Assert.True(fixture.Vm.Plans.IsHistory);
        Assert.Same(opened, fixture.Vm.Plans.Original);
        Assert.Empty(await fixture.SavedAsync());
    }

    [Fact]
    public async Task OpeningHistoryDiscardsPendingSqlAnalysis()
    {
        using var fixture = await Fixture.CreateAsync(autosave: true);
        fixture.Workflow.SqlReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var analyzing = ExecuteAsync(fixture.Vm.OptimizeCommand);
        fixture.Vm.OpenHistory(Snapshot());
        var opened = fixture.Vm.Plans.Original;
        fixture.Workflow.SqlReply.SetResult(new(fixture.Workflow.ParseSql(Sql), []));
        await analyzing;
        Assert.True(fixture.Vm.Plans.IsHistory);
        Assert.Same(opened, fixture.Vm.Plans.Original);
        Assert.Empty(await fixture.SavedAsync());
    }

    [Fact]
    public async Task OfflinePlanAutosavesOnceAndSurvivesConnectionChangesButNewSqlClearsTheDisplayedResult()
    {
        using var fixture = await Fixture.CreateAsync(autosave: true);
        await fixture.Vm.Offline.LoadJsonAsync("plan.json");
        await fixture.Vm.Offline.AnalyzeAsync();
        Assert.True(fixture.Vm.Plans.IsOfflineFile);
        Assert.Equal(Sql, fixture.Vm.SqlText);
        Assert.Equal(0, fixture.Workflow.EnrichmentCalls);
        Assert.Equal(0, fixture.Explain.EstimatedCalls + fixture.Explain.ActualCalls);
        var saved = Assert.Single(await fixture.SavedAsync()).Entry;
        Assert.True(saved.IsPlanOnly);
        Assert.Equal(0, saved.StatementIndex);
        var visible = fixture.Vm.Plans.Original;
        fixture.Session.Clear(); fixture.Vm.RefreshConnectionStatus();
        Assert.Same(visible, fixture.Vm.Plans.Original);
        Assert.True(fixture.Vm.Plans.IsOfflineFile);
        fixture.Vm.SqlText = "SELECT 7;";
        Assert.False(fixture.Vm.Plans.HasPlan);
        Assert.Empty(fixture.Vm.Diagnostics.Items);
        Assert.Null(fixture.Vm.CaptureCurrent(true));
        Assert.Single(await fixture.SavedAsync());
    }

    [Fact]
    public async Task ReplacingOfflineInputDoesNotClearUnrelatedHistory()
    {
        using var fixture = await Fixture.CreateAsync();
        await fixture.Vm.Offline.LoadJsonAsync("plan.json");
        await fixture.Vm.Offline.AnalyzeAsync();
        fixture.Vm.OpenHistory(Snapshot());
        var visible = fixture.Vm.Plans.Original;
        fixture.Reader.Text = "invalid json";
        await fixture.Vm.Offline.LoadJsonAsync("broken.json");
        Assert.True(fixture.Vm.Plans.IsHistory);
        Assert.Same(visible, fixture.Vm.Plans.Original);
        Assert.NotEmpty(fixture.Vm.Diagnostics.Items);
    }

    private static AnalysisHistoryEntry Snapshot()
    {
        var child = new PlanNode { NodeType = "Seq Scan", RelationName = "saved_table" };
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1, StatementType = "SELECT" }, new(1, child)), [],
            [new(child) { PlanIndex = 1, RuleId = "SEQ_SCAN", Title = "Mentett találat" }]);
        return HistorySnapshot.Capture(result, "SELECT * FROM saved_table", true, label: "Mentett próba");
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "preview-integration", Guid.NewGuid().ToString("N"));
        public DatabaseSession Session { get; } = new();
        public Workflow Workflow { get; }
        public Explain Explain { get; }
        public Measurement Measurement { get; } = new();
        public Reader Reader { get; }
        public QuickOptimizationViewModel Vm { get; private set; } = null!;
        private Fixture(bool workflowMode)
        {
            Workflow = new(!workflowMode);
            Explain = new(workflowMode ? WorkflowPlanJson : PlanJson);
            Reader = new() { Text = workflowMode ? Sql : PlanJson };
        }
        public static async Task<Fixture> CreateAsync(bool autosave = false, ISqlRewritePreparationService? sqlPreparation = null, bool workflowMode = false)
        {
            var fixture = new Fixture(workflowMode);
            var settings = new UserSettingsService(Path.Combine(fixture._directory, "settings.json"));
            await settings.SaveAsync(new() { HistoryDirectory = Path.Combine(fixture._directory, "history"), SaveAnalysisHistory = autosave, IncludeSourceFiles = true });
            fixture.Session.Set(new() { Database = "test", Username = "tester" }, "test-only-password");
            fixture.Vm = new(new FileDialogService(), fixture.Reader, fixture.Session, fixture.Workflow,
                new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), fixture.Measurement,
                explainService: fixture.Explain, history: new QuickHistoryViewModel(settings), sqlPreparation: sqlPreparation);
            fixture.Vm.SqlText = Sql;
            return fixture;
        }
        public async Task<List<LoadedHistoryEntry>> SavedAsync() => (await new AnalysisHistoryService().LoadAllAsync(Path.Combine(_directory, "history"))).Entries;
        public async Task<Guid[]> SavedIdsAsync() => (await SavedAsync()).Select(e => e.Entry.Id).OrderBy(id => id).ToArray();
        public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
    }
    private sealed class Reader : ITextFileReader
    {
        public string Text = PlanJson;
        public TaskCompletionSource<string>? Reply;
        public Task<string> ReadAsync(string path) => Reply?.Task ?? Task.FromResult(Text);
    }
    private sealed class Explain(string defaultJson = PlanJson) : IDatabaseExplainService
    {
        public int EstimatedCalls, ActualCalls;
        public TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string>? Reply;
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        { EstimatedCalls++; Entered.TrySetResult(true); return Reply?.Task ?? Task.FromResult(defaultJson); }
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        { ActualCalls++; Entered.TrySetResult(true); return Reply?.Task ?? Task.FromResult(defaultJson); }
    }
    private sealed class Workflow(bool includeFindings = true) : IAnalysisWorkflowService
    {
        public int SqlCalls, EnrichmentCalls;
        public TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<SqlDocumentAnalysis>? SqlReply;
        public SqlParseSummary ParseSql(string sql) => new PostgreSqlQueryService().ParseSummary(sql);
        public Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default)
        {
            SqlCalls++;
            Entered.TrySetResult(true);
            return SqlReply?.Task ?? Task.FromResult(Document(sql));
        }
        public SqlDocumentAnalysis Document(string sql) => new(ParseSql(sql), includeFindings ? [new() { StatementIndex = 1, RuleId = "SELECT_STAR", Title = "SQL próba" }] : []);
        public Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<PlanAnalysisFinding>>(includeFindings ? plans.Select(p => new PlanAnalysisFinding(p.Root.Children.LastOrDefault() ?? p.Root)
            { PlanIndex = p.PlanIndex, RuleId = "SEQ_SCAN", Title = "Terv próba" }).ToArray() : []);
        public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null) => new PostgreSqlPlanService().ParsePlans(json, origin);
        public CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings)
        {
            var result = new CombinedAnalysisResult(pair, sqlFindings, planFindings);
            if (result.PlanFindings.FirstOrDefault() is { } finding) result.CombinedFindings.Add(new()
            { RuleId = "LINKED", Title = "Kapcsolt próba", Description = "Leírás", Recommendation = "Javaslat", RelatedPlanFinding = finding, SqlObservation = "SQL", PlanObservation = "Terv" });
            return result;
        }
        public Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default)
        { EnrichmentCalls++; return Task.CompletedTask; }
        public IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result) => throw new InvalidOperationException("No metadata calls expected.");
    }
    private static QueryBenchmark DefaultBenchmark() => new([new(1, true, 10, 4), new(2, false, 11, 5), new(3, true, 12, 6)]);

    private sealed class Measurement(Func<SqlRewriteSuggestion, SqlRewriteComparison>? comparison = null) : IQuickOptimizationMeasurementService
    {
        public int Calls;
        public SqlRewriteComparison? Last;
        public TaskCompletionSource<SqlRewriteComparison>? Reply;
        public TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Cancellation;
        public Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password, int measurementPairs,
            IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            Cancellation = cancellationToken;
            Last = comparison is null ? DefaultComparison(suggestion) : comparison(suggestion);
            Entered.TrySetResult(true);
            return Reply?.Task ?? Task.FromResult(Last);
        }
        private static SqlRewriteComparison DefaultComparison(SqlRewriteSuggestion suggestion)
        {
            var originalPlan = new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan", RelationName = "orders" });
            var suggestedPlan = new ExecutionPlan(1, new PlanNode { NodeType = "Index Scan", RelationName = "orders" });
            var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1, StatementType = "SELECT" }, originalPlan), [], []);
            return new(result, suggestion, suggestedPlan, [], [], new() { StatementIndex = 1 })
            {
                Execution = new(new(ResultCheckStatus.MatchingRows, "Azonos eredmény", 1, 1),
                    DefaultBenchmark(), "", "", DateTimeOffset.UtcNow)
            };
        }
        public void Complete() => Reply!.SetResult(Last!);
    }
}
