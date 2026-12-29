using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class ExecutionPlanAnalysisServiceTests
{
    private const string Json = """[{"Plan":{"Node Type":"Result","Actual Rows":1},"Execution Time":1}]""";
    private static readonly DatabaseConnectionOptions Source = new() { Host = "host", Database = "lab", Schema = "public", Username = "reader" };
    private static SqlRewriteSuggestion Suggestion => new() { RuleId = "test", Title = "test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 2", Explanation = "", Preconditions = "" };
    private static RewriteExecutionReport Report => new(new(ResultCheckStatus.Different, "Eltérő sorok", 1, 1), new QueryBenchmark([new(1, true, 2, 1), new(2, false, 2, 1), new(3, true, 2, 1)]), Json, Json, DateTimeOffset.UtcNow);
    private static ExecutionPlanAnalysisService Create(RecordingExplainService explain) => new(
        new AnalysisWorkflowService(new SqlAnalysisService([]), new PlanAnalysisService([]), new CombinedAnalysisService([]), new NoMetadata()), explain);

    [Fact]
    public async Task ReadingSavedComparisonPreservesMeasuredSourcesWithoutDatabaseCalls()
    {
        var explain = new RecordingExplainService();
        var report = Report;
        var service = Create(explain);
        var result = await service.ReadComparisonAsync(Suggestion, report, Source);
        var (comparison, suggested) = service.CompleteComparison(result);

        Assert.Equal(0, explain.Calls);
        Assert.Same(report, comparison.Execution);
        Assert.Equal("SELECT 1", comparison.Original.Pair.Plan.Origin!.SqlText);
        Assert.Equal("SELECT 2", suggested.Pair.Plan.Origin!.SqlText);
        Assert.Equal(Source.Database, suggested.Pair.Plan.Origin.Database);
        Assert.Equal(report.CapturedAt, suggested.Pair.Plan.Origin.CapturedAt);
        Assert.Equal(PlanCaptureMode.Actual, suggested.Pair.Plan.Origin.Mode);
        Assert.Equal(ResultCheckStatus.Different, comparison.Execution!.ResultCheck.Status);
    }

    [Theory]
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("UPDATE orders SET amount = 0")]
    [InlineData("SELECT FROM")]
    public async Task InvalidSavedSqlCannotBePresentedAsAComparison(string sql)
    {
        var explain = new RecordingExplainService();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Create(explain).ReadComparisonAsync(Suggestion with { SuggestedSql = sql }, Report, Source));
        Assert.Equal(0, explain.Calls);
    }

    [Fact]
    public async Task MultipleSavedPlansAndCancellationAreRejected()
    {
        var service = Create(new RecordingExplainService());
        var report = Report with { SuggestedPlanJson = """[{"Plan":{"Node Type":"Result"}},{"Plan":{"Node Type":"Result"}}]""" };
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ReadComparisonAsync(Suggestion, report, Source));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ReadComparisonAsync(Suggestion, Report, Source, new CancellationToken(true)));
    }

    private sealed class NoMetadata : IDatabaseIndexMetadataService
    {
        public Task<DatabaseTableMetadata?> GetTableAsync(DatabaseConnectionOptions options, string password, DatabaseTableReference table, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Mentett tervekhez nem kérünk adatbázis-metaadatot.");
    }
}
