using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class QuickOptimizationRewriteMeasurementTests
{
    private const string PlanJson = """[{"Plan":{"Node Type":"Result","Plan Rows":1},"Execution Time":1}]""";
    private static SqlRewriteSuggestion Suggestion() => new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault())
        .SuggestCombined("SELECT x FROM (VALUES (1), (1), (NULL::int)) t(x) WHERE x IN (1)")!;
    private static DatabaseConnectionOptions Options() => new() { Host = "localhost", Database = "test", Schema = "public", Username = "reader" };

    private static QuickOptimizationMeasurementService Create(IDatabaseExplainService explain, IRewriteExecutionService execution, IDatabaseMetadataService? metadata = null,
        IDatabaseIndexMetadataService? indexMetadata = null)
    {
        var sql = new SqlAnalysisService([new FunctionOnColumnRule()]);
        var plans = new PlanAnalysisService([]);
        var workflow = new AnalysisWorkflowService(sql, plans, new CombinedAnalysisService([]), indexMetadata ?? new FakeIndexMetadata());
        return new(workflow, explain, new SqlRewriteComparisonService(explain, sql, plans, metadata, executionService: execution));
    }

    [Fact]
    public async Task BuildsRealSourceAndPassesFivePairsToExistingComparison()
    {
        const int pairs = 5;
        var explain = new FakeExplain();
        var execution = new FakeExecution();
        var suggestion = Suggestion();
        var progress = new CapturedProgress();
        var result = await Create(explain, execution).MeasureAsync(suggestion, Options(), "test-password", pairs, progress);

        Assert.Equal(1, explain.Calls);
        Assert.Equal(suggestion.OriginalSql, explain.Sql);
        Assert.Equal(1, execution.Calls);
        Assert.Equal(suggestion.OriginalSql, execution.OriginalSql);
        Assert.Equal(suggestion.SuggestedSql, execution.SuggestedSql);
        Assert.Equal(pairs, result.Execution!.Benchmark.Samples.Count);
        var origin = result.Original.Pair.Plan.Origin!;
        Assert.Equal(PlanSourceKind.Database, origin.Source);
        Assert.Equal(PlanCaptureMode.Actual, origin.Mode);
        Assert.Equal(suggestion.OriginalSql, origin.SqlText);
        Assert.Equal(PlanOriginMatcher.HashDocument(suggestion.OriginalSql), origin.DocumentHash);
        Assert.Equal("test", origin.Database);
        Assert.Equal(PlanCaptureMode.Actual, result.ComparisonOriginalPlan.Origin!.Mode);
        Assert.Equal(PlanCaptureMode.Actual, result.SuggestedPlan.Origin!.Mode);
        Assert.Equal(ResultCheckStatus.MatchingRows, result.Execution.ResultCheck.Status);
        Assert.Contains("Mérési folyamatjelzés", progress.Messages);
    }

    [Fact]
    public async Task ConnectionIsSnapshottedBeforeAwaitingDatabase()
    {
        var explain = new FakeExplain { Response = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var execution = new FakeExecution();
        var options = Options();
        var running = Create(explain, execution).MeasureAsync(Suggestion(), options, "test-password", 5);
        await explain.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        options.Database = "changed";
        options.Host = "elsewhere";
        explain.Response.SetResult(PlanJson);
        var result = await running;
        Assert.Equal("test", execution.Options!.Database);
        Assert.Equal("localhost", execution.Options.Host);
        Assert.Equal("test", result.SuggestedPlan.Origin!.Database);
    }

    [Theory]
    [InlineData("SELECT FROM;")]
    [InlineData("SELECT 1; SELECT 2;")]
    [InlineData("DELETE FROM orders;")]
    public async Task InvalidOriginalIsRejectedBeforeContactingDatabase(string sql)
    {
        var explain = new FakeExplain();
        var execution = new FakeExecution();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Create(explain, execution).MeasureAsync(Suggestion() with { OriginalSql = sql }, Options(), "", 5));
        Assert.Equal(0, explain.Calls);
        Assert.Equal(0, execution.Calls);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task InvalidPairCountIsRejectedBeforeContactingDatabase(int pairs)
    {
        var explain = new FakeExplain();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Create(explain, new FakeExecution()).MeasureAsync(Suggestion(), Options(), "", pairs));
        Assert.Equal(0, explain.Calls);
    }

    [Fact]
    public async Task FailedMetadataPreconditionPreventsMeasurement()
    {
        var explain = new FakeExplain();
        var execution = new FakeExecution();
        var suggestion = Suggestion() with { MetadataRequirement = new(new("public", "t", "x"), RewriteTypeRequirement.Integer) };
        var error = await Assert.ThrowsAsync<RewriteMetadataException>(() => Create(explain, execution, new TextColumnMetadata()).MeasureAsync(suggestion, Options(), "", 5));
        Assert.True(error.Check.BlocksExecution);
        Assert.Equal(1, explain.Calls);
        Assert.Equal(0, execution.Calls);
    }

    [Fact]
    public async Task CancellationDiscardsLatePlanAndDoesNotStartMeasurement()
    {
        var explain = new FakeExplain { Response = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var execution = new FakeExecution();
        using var cancellation = new CancellationTokenSource();
        var running = Create(explain, execution).MeasureAsync(Suggestion(), Options(), "", 5, cancellationToken: cancellation.Token);
        await explain.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();
        explain.Response.SetResult(PlanJson);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Equal(0, execution.Calls);
    }

    private static SqlRewriteSuggestion TableSuggestion() => new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault())
        .SuggestCombined("SELECT c.id FROM lab.customers c WHERE lower(c.name)='a' AND c.id IN (1)")!;

    [Fact]
    public async Task CompletedMeasurementEnrichesActualOriginalOnceAndKeepsEvidenceForHistory()
    {
        var metadata = new FakeIndexMetadata();
        var execution = new FakeExecution
        {
            OriginalPlanJson = """[{"Plan":{"Node Type":"Index Scan","Relation Name":"customers","Schema":"lab","Index Name":"idx_lower","Actual Loops":1,"Actual Rows":2,"Actual Total Time":1},"Execution Time":1}]"""
        };
        var suggestion = TableSuggestion();
        var result = await Create(new FakeExplain(), execution, indexMetadata: metadata).MeasureAsync(suggestion, Options(), "", 5);

        Assert.Equal(1, metadata.Calls);
        Assert.Equal(new DatabaseTableReference("lab", "customers"), metadata.Reference);
        Assert.Equal("Index Scan", result.Original.Pair.Plan.Root.NodeType);
        Assert.Same(result.Original.Pair.Plan, result.ComparisonOriginalPlan);
        Assert.Null(result.MeasuredOriginalPlan);
        Assert.Equal(PlanCaptureMode.Actual, result.Original.Pair.Plan.Origin!.Mode);
        Assert.Equal(suggestion.OriginalSql, result.Original.Pair.Plan.Origin.SqlText);
        var finding = Assert.Single(result.Original.SqlFindings);
        Assert.Contains(result.Original.GetSqlFindingAssessment(finding)!.Evidence,
            e => e.Source == EvidenceSource.DatabaseMetadata && e.Detail.Contains("A terv már megnevez") && e.Detail.Contains("idx_lower"));
        var history = new AnalysisHistoryMapper().Map(result.Original, true, suggestion.OriginalSql, execution.OriginalPlanJson);
        Assert.NotSame(result.Original.IndexAssessment, history.IndexAssessment);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(result.Original.IndexAssessment), System.Text.Json.JsonSerializer.Serialize(history.IndexAssessment));
        Assert.Contains(history.IndexAssessment!.Items, item => item.RelatedSqlRuleId == finding.RuleId && item.SqlSourceOffset == finding.SourceOffset);
        Assert.Equal(1, execution.Calls);
    }

    [Fact]
    public async Task MetadataFailureDoesNotDiscardCompletedMeasurement()
    {
        var metadata = new FakeIndexMetadata { Failure = new InvalidOperationException("Metaadat nem érhető el") };
        var result = await Create(new FakeExplain(), new FakeExecution(), indexMetadata: metadata)
            .MeasureAsync(TableSuggestion(), Options(), "", 5);
        Assert.Equal(ResultCheckStatus.MatchingRows, result.Execution!.ResultCheck.Status);
        Assert.Equal(5, result.Execution.Benchmark.Samples.Count);
        Assert.Contains(result.Original.IndexAssessment!.Notices, n => n.Contains("nem sikerült lekérni"));
    }

    [Fact]
    public async Task CancellationDuringMetadataEnrichmentDiscardsLateResult()
    {
        var metadata = new FakeIndexMetadata { Response = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var execution = new FakeExecution();
        using var cancellation = new CancellationTokenSource();
        var running = Create(new FakeExplain(), execution, indexMetadata: metadata)
            .MeasureAsync(TableSuggestion(), Options(), "", 5, cancellationToken: cancellation.Token);
        await metadata.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, execution.Calls);
        cancellation.Cancel();
        metadata.Response.SetResult(metadata.Table);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }

    [PostgreSqlMetadataFact]
    public async Task LiveQuickWorkflowVerifiesAndMeasuresGeneratedSuggestion()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        var options = new DatabaseConnectionOptions
        {
            Host = builder.Host!,
            Port = builder.Port,
            Database = builder.Database!,
            Username = builder.Username!,
            Schema = "public",
            TlsMode = DatabaseTlsMode.Disable
        };
        var result = await Create(new PostgreSqlExplainService(), new PostgreSqlRewriteExecutionService(), new PostgreSqlMetadataService())
            .MeasureAsync(Suggestion(), options, builder.Password ?? "", 5);
        Assert.Equal(ResultCheckStatus.MatchingRows, result.Execution!.ResultCheck.Status);
        Assert.Equal(2, result.Execution.ResultCheck.OriginalRows);
        Assert.Equal(5, result.Execution.Benchmark.Samples.Count);
        Assert.Equal(PlanCaptureMode.Actual, result.Original.Pair.Plan.Origin!.Mode);
        Assert.Equal(PlanCaptureMode.Actual, result.ComparisonOriginalPlan.Origin!.Mode);
        Assert.NotNull(result.ComparisonOriginalPlan.ExecutionTime);
    }

    private sealed class FakeExplain : IDatabaseExplainService
    {
        public int Calls { get; private set; }
        public string? Sql { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string>? Response { get; init; }
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        {
            Calls++;
            Sql = sql;
            Started.TrySetResult();
            return Response?.Task ?? Task.FromResult(PlanJson);
        }
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Actual measurements must use the shared comparison executor.");
    }

    private sealed class FakeExecution : IRewriteExecutionService
    {
        public string OriginalPlanJson { get; init; } = PlanJson;
        public int Calls { get; private set; }
        public DatabaseConnectionOptions? Options { get; private set; }
        public string? OriginalSql { get; private set; }
        public string? SuggestedSql { get; private set; }
        public Task<RewriteExecutionReport> RunAsync(DatabaseConnectionOptions options, string password, string originalSql, string suggestedSql, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The configured measurement count must be forwarded.");
        public Task<RewriteExecutionReport> RunMeasuredAsync(DatabaseConnectionOptions options, string password, string originalSql, string suggestedSql,
            int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            Options = options;
            OriginalSql = originalSql;
            SuggestedSql = suggestedSql;
            progress?.Report("Mérési folyamatjelzés");
            return Task.FromResult(new RewriteExecutionReport(new(ResultCheckStatus.MatchingRows, "Egyező sorok", 2, 2),
                new QueryBenchmark(Enumerable.Range(1, measurementPairs).Select(i => new BenchmarkSample(i, i % 2 == 1, 10 + i, 5 + i))),
                OriginalPlanJson, PlanJson, DateTimeOffset.UtcNow));
        }
    }

    private sealed class TextColumnMetadata : IDatabaseMetadataService
    {
        public Task<DatabaseColumnMetadata?> GetColumnAsync(DatabaseConnectionOptions options, string password, DatabaseColumnReference column, CancellationToken cancellationToken = default)
            => Task.FromResult<DatabaseColumnMetadata?>(new("public", "t", "x", "pg_catalog", "text", "text", false, true));
    }

    private sealed class FakeIndexMetadata : IDatabaseIndexMetadataService
    {
        public int Calls { get; private set; }
        public DatabaseTableReference? Reference { get; private set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<DatabaseTableMetadata?>? Response { get; init; }
        public Exception? Failure { get; init; }
        public DatabaseTableMetadata Table { get; } = new()
        {
            Schema = "lab",
            Table = "customers",
            Indexes = [new() { Name = "idx_lower", IsValid = true, IsReady = true, IsLive = true, Method = "btree", Elements = [new() { Position = 1, Definition = "lower(name)" }] }]
        };
        public Task<DatabaseTableMetadata?> GetTableAsync(DatabaseConnectionOptions options, string password, DatabaseTableReference table, CancellationToken cancellationToken = default)
        {
            Calls++;
            Reference = table;
            Started.TrySetResult();
            if (Failure is not null) throw Failure;
            return Response?.Task ?? Task.FromResult<DatabaseTableMetadata?>(table == new DatabaseTableReference("lab", "customers") ? Table : null);
        }
    }

    private sealed class CapturedProgress : IProgress<string>
    {
        public List<string> Messages { get; } = [];
        public void Report(string message) => Messages.Add(message);
    }
}
