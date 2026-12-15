using System.IO;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class OfflineAnalysisViewModelTests
{
    [Fact]
    public async Task PlanOnlyNeverAnalyzesSqlOrReadsDatabaseAndInfersMeasuredMode()
    {
        var fixture = new Fixture();
        fixture.Workflow.Plans = [new(1, new() { NodeType = "Result", ActualRows = 1, ActualLoops = 1 })];
        await fixture.Vm.LoadJsonAsync("plan.json");
        Assert.True(fixture.Vm.CanAnalyze);
        Assert.Equal(PlanCaptureMode.Actual, fixture.Vm.SelectedPlan!.Origin!.Mode);
        await fixture.Vm.AnalyzeAsync();
        Assert.NotNull(fixture.Result);
        Assert.True(fixture.Result!.IsOffline);
        Assert.Equal(0, fixture.Result.Pair.Statement.StatementIndex);
        Assert.Empty(fixture.Result.SqlFindings);
        Assert.Equal(0, fixture.Workflow.SqlAnalysisCalls);
        Assert.Equal(0, fixture.Workflow.Combines);
        Assert.Equal(0, fixture.Workflow.DatabaseCalls);
    }

    [Fact]
    public async Task MultiplePlansAndStatementsRequireSelectionAndExplicitPairing()
    {
        var fixture = new Fixture();
        fixture.Workflow.Plans = [Plan(1), Plan(2)];
        fixture.Workflow.Summary = new() { Statements = [Statement(1), Statement(2)] };
        await fixture.Vm.LoadJsonAsync("plans.json");
        Assert.Null(fixture.Vm.SelectedPlan);
        await fixture.Vm.LoadSqlAsync("queries.sql");
        Assert.Null(fixture.Vm.SelectedStatement);
        fixture.Vm.SelectedPlan = fixture.Vm.Plans[1];
        fixture.Vm.SelectedStatement = fixture.Vm.Statements[1];
        Assert.False(fixture.Vm.CanAnalyze);
        fixture.Vm.PairConfirmed = true;
        Assert.True(fixture.Vm.CanAnalyze);
        await fixture.Vm.AnalyzeAsync();
        Assert.Equal(2, fixture.Result!.Pair.Plan.PlanIndex);
        Assert.Equal(2, fixture.Result.Pair.Statement.StatementIndex);
        Assert.Equal(2, Assert.Single(fixture.Result.SqlFindings).StatementIndex);
        Assert.Equal(2, Assert.Single(fixture.Result.PlanFindings).PlanIndex);
        Assert.Equal(1, fixture.Workflow.Combines);
        fixture.Vm.SelectedPlan = fixture.Vm.Plans[0];
        Assert.False(fixture.Vm.PairConfirmed);
        Assert.False(fixture.Vm.CanAnalyze);
    }

    [Fact]
    public async Task InvalidReplacementClearsOfflineDisplayAndDoesNotReusePreviousPlan()
    {
        var fixture = new Fixture();
        await fixture.Vm.LoadJsonAsync("plan.json");
        await fixture.Vm.AnalyzeAsync();
        Assert.NotNull(fixture.Result);
        fixture.Workflow.ThrowJson = true;
        await fixture.Vm.LoadJsonAsync("bad.json");
        Assert.Null(fixture.Result);
        Assert.Empty(fixture.Vm.Plans);
        Assert.False(fixture.Vm.CanAnalyze);
        Assert.Contains("nem érvényes", fixture.Vm.Status);
    }

    [Fact]
    public async Task SourceChangeDuringAnalysisRejectsLateResultAndDoesNotSaveIt()
    {
        var fixture = new Fixture();
        fixture.Workflow.PlanReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await fixture.Vm.LoadJsonAsync("first.json");
        int saves = 0;
        fixture.Vm.RecordAnalysis = (_, _) => { saves++; return Task.CompletedTask; };
        var pending = fixture.Vm.AnalyzeAsync();
        await fixture.Vm.LoadJsonAsync("replacement.json");
        fixture.Workflow.PlanReply.SetResult([]);
        await pending;
        Assert.Null(fixture.Result);
        Assert.Equal(0, saves);
        Assert.False(fixture.Vm.IsBusy);
    }

    [Fact]
    public async Task ClearingSqlCancelsPendingLoadAndRetainsPlanOnlyMode()
    {
        var fixture = new Fixture();
        await fixture.Vm.LoadJsonAsync("plan.json");
        fixture.Reader.SqlReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = fixture.Vm.LoadSqlAsync("pending.sql");
        fixture.Vm.ClearSql();
        fixture.Reader.SqlReply.SetResult("SELECT 1");
        await pending;
        Assert.False(fixture.Vm.HasSql);
        Assert.Empty(fixture.Vm.Statements);
        Assert.True(fixture.Vm.CanAnalyze);
    }

    [Fact]
    public async Task RecordingKeepsWholeDocumentForMultiStatementSourceOffsets()
    {
        var fixture = new Fixture();
        fixture.Reader.Text = "SELECT 1; SELECT 2;";
        fixture.Workflow.Summary = new() { Statements = [Statement(1), new() { StatementIndex = 2, StatementType = "SELECT", TextStart = 10, TextLength = 9 }] };
        string? recordedSql = null;
        fixture.Vm.RecordAnalysis = (_, sql) => { recordedSql = sql; return Task.CompletedTask; };
        await fixture.Vm.LoadJsonAsync("plan.json");
        await fixture.Vm.LoadSqlAsync("queries.sql");
        fixture.Vm.SelectedStatement = fixture.Vm.Statements[1];
        Assert.Equal("SELECT 2;", fixture.Vm.SqlPreview);
        fixture.Vm.PairConfirmed = true;
        await fixture.Vm.AnalyzeAsync();
        Assert.Equal("SELECT 1; SELECT 2;", recordedSql);
        Assert.Equal(2, fixture.Result!.Pair.Statement.StatementIndex);
        Assert.Equal(10, fixture.Result.Pair.Statement.TextStart);
    }

    [Fact]
    public async Task SavingFailureKeepsPublishedAnalysisAndReportsSaveError()
    {
        var fixture = new Fixture();
        fixture.Vm.RecordAnalysis = (_, _) => throw new IOException("test");
        await fixture.Vm.LoadJsonAsync("plan.json");
        await fixture.Vm.AnalyzeAsync();
        Assert.NotNull(fixture.Result);
        Assert.Contains("előzménymentés nem sikerült", fixture.Vm.Status);
    }

    private static ExecutionPlan Plan(int index) => new(index, new PlanNode { NodeType = "Seq Scan", PlanRows = 100, TotalCost = 8 });
    private static SqlStatementSummary Statement(int index) => new() { StatementIndex = index, StatementType = "SELECT" };
    private sealed class Fixture
    {
        public readonly FakeWorkflow Workflow = new();
        public readonly Reader Reader = new();
        public CombinedAnalysisResult? Result;
        public OfflineAnalysisViewModel Vm { get; }
        public Fixture() => Vm = new(Workflow, Reader, () => null, () => null, new SqlRewriteService([]), (result, _) => Result = result, () => Result = null);
    }
    private sealed class Reader : ITextFileReader
    {
        public string Text = "SELECT 1;";
        public TaskCompletionSource<string>? SqlReply;
        public Task<string> ReadAsync(string path) => path.EndsWith(".sql") && SqlReply is not null ? SqlReply.Task : Task.FromResult(Text);
    }
    private sealed class FakeWorkflow : IAnalysisWorkflowService
    {
        public IReadOnlyList<ExecutionPlan> Plans = [Plan(1)];
        public SqlParseSummary Summary = new() { Statements = [Statement(1)] };
        public bool ThrowJson;
        public int SqlAnalysisCalls, Combines, DatabaseCalls;
        public TaskCompletionSource<IReadOnlyList<PlanAnalysisFinding>>? PlanReply;
        public SqlParseSummary ParseSql(string sql) => Summary;
        public Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default)
        {
            SqlAnalysisCalls++;
            return Task.FromResult(new SqlDocumentAnalysis(Summary, Summary.Statements.Select(s => new SqlAnalysisFinding { StatementIndex = s.StatementIndex, RuleId = "SELECT_STAR" }).ToArray()));
        }
        public Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default) => PlanReply?.Task
            ?? Task.FromResult<IReadOnlyList<PlanAnalysisFinding>>(plans.Select(p => new PlanAnalysisFinding(p.Root) { PlanIndex = p.PlanIndex, RuleId = "SEQ_SCAN" }).ToArray());
        public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null) => ThrowJson ? throw new FormatException("test") : Plans.ToList();
        public CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings)
        { Combines++; return new(pair, sqlFindings, planFindings); }
        public Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default)
        { DatabaseCalls++; throw new InvalidOperationException("Offline must not query a database."); }
        public IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result)
        { DatabaseCalls++; throw new InvalidOperationException("Offline must not query a database."); }
    }
}
