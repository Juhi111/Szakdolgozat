using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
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

    private static QuickOptimizationMeasurementService Create(IDatabaseExplainService explain, IRewriteExecutionService execution, IDatabaseMetadataService? metadata = null)
    {
        var sql = new SqlAnalysisService([]);
        var plans = new PlanAnalysisService([]);
        var workflow = new AnalysisWorkflowService(sql, plans, new CombinedAnalysisService([]), new PostgreSqlIndexMetadataService());
        return new(workflow, explain, new SqlRewriteComparisonService(explain, sql, plans, metadata, executionService: execution));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public async Task BuildsRealSourceAndPassesPairCountToExistingComparison(int pairs)
    {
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
        Assert.Equal(PlanCaptureMode.Estimated, origin.Mode);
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

    [Fact]
    public async Task InvalidPairCountIsRejectedBeforeContactingDatabase()
    {
        var explain = new FakeExplain();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Create(explain, new FakeExecution()).MeasureAsync(Suggestion(), Options(), "", 4));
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

    [PostgreSqlMetadataFact]
    public async Task LiveQuickWorkflowVerifiesAndMeasuresGeneratedSuggestion()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        var options = new DatabaseConnectionOptions
        {
            Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!,
            Schema = "public", TlsMode = DatabaseTlsMode.Disable
        };
        var result = await Create(new PostgreSqlExplainService(), new PostgreSqlRewriteExecutionService(), new PostgreSqlMetadataService())
            .MeasureAsync(Suggestion(), options, builder.Password ?? "", 3);
        Assert.Equal(ResultCheckStatus.MatchingRows, result.Execution!.ResultCheck.Status);
        Assert.Equal(2, result.Execution.ResultCheck.OriginalRows);
        Assert.Equal(3, result.Execution.Benchmark.Samples.Count);
        Assert.Equal(PlanCaptureMode.Estimated, result.Original.Pair.Plan.Origin!.Mode);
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
                PlanJson, PlanJson, DateTimeOffset.UtcNow));
        }
    }

    private sealed class TextColumnMetadata : IDatabaseMetadataService
    {
        public Task<DatabaseColumnMetadata?> GetColumnAsync(DatabaseConnectionOptions options, string password, DatabaseColumnReference column, CancellationToken cancellationToken = default)
            => Task.FromResult<DatabaseColumnMetadata?>(new("public", "t", "x", "pg_catalog", "text", "text", false, true));
    }

    private sealed class CapturedProgress : IProgress<string>
    {
        public List<string> Messages { get; } = [];
        public void Report(string message) => Messages.Add(message);
    }
}
