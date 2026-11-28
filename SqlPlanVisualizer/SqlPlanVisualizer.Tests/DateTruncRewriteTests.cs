using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;
namespace SqlPlanVisualizer.Tests;

public class DateTruncRewriteTests
{
    [Theory]
    [InlineData("day", "2024-02-29", "2024-03-01")]
    [InlineData("month", "2024-02-01", "2024-03-01")]
    [InlineData("year", "2024-01-01", "2025-01-01")]
    public void Range_UsesExactExclusiveEnd(string part, string start, string end)
    {
        string sql = $"SELECT c.id FROM lab.events c WHERE date_trunc('{part}',c.ts)=TIMESTAMP '{start}'";
        var suggestion = Assert.Single(new DateTruncRangeRewriteRule().Suggest(sql));
        Assert.Contains(end, suggestion.SuggestedSql);
        Assert.DoesNotContain("date_trunc", suggestion.SuggestedSql);
        Assert.Equal(RewriteTypeRequirement.Timestamp, suggestion.MetadataRequirement!.Type);
        Assert.Equal(new DatabaseColumnReference("lab", "events", "ts"), suggestion.MetadataRequirement.Column);
        Assert.Single(new DateTruncInPredicateRule().Analyze(new PostgreSqlQueryService().ParseSummary(sql).Statements[0]));
        var reversed = sql.Replace($"date_trunc('{part}',c.ts)=TIMESTAMP '{start}'", $"TIMESTAMP '{start}'=pg_catalog.date_trunc('{part}',c.ts)");
        Assert.Single(new DateTruncRangeRewriteRule().Suggest(reversed));
    }

    [Theory]
    [InlineData("date_trunc('month',ts)=TIMESTAMP '2024-01-02'")]
    [InlineData("date_trunc('year',ts)=DATE '2024-02-01'")]
    [InlineData("date_trunc('day',ts)=TIMESTAMP '2024-01-01 12:00:00'")]
    [InlineData("date_trunc('month',ts)=TIMESTAMPTZ '2024-01-01+01'")]
    [InlineData("date_trunc('month',ts,'UTC')=TIMESTAMP '2024-01-01'")]
    [InlineData("date_trunc('month',ts)>=DATE '2024-01-01'")]
    [InlineData("date_trunc('month',ts)=NULL")]
    [InlineData("date_trunc('month',ts)=$1")]
    [InlineData("date_trunc('month',ts)=DATE '9999-01-01'")]
    [InlineData("date_trunc('month',ts)=DATE 'infinity'")]
    [InlineData("lab.date_trunc('month',ts)=DATE '2024-01-01'")]
    [InlineData("date_trunc('week',ts)=DATE '2024-01-01'")]
    [InlineData("date_trunc('month',ts)=DATE '01/02/2024'")]
    public void UnsupportedOrAmbiguousShape_IsNotRewritten(string predicate) => Assert.Empty(new DateTruncRangeRewriteRule().Suggest("SELECT * FROM lab.events WHERE " + predicate));

    [Theory]
    [InlineData("timestamp", false, "pg_catalog", MetadataCheckStatus.Passed)]
    [InlineData("timestamptz", false, "pg_catalog", MetadataCheckStatus.Failed)]
    [InlineData("date", false, "pg_catalog", MetadataCheckStatus.Failed)]
    [InlineData("timestamp", true, "pg_catalog", MetadataCheckStatus.Failed)]
    [InlineData("timestamp", false, "custom", MetadataCheckStatus.Failed)]
    public void TypePrecondition_MustBeProven(string type, bool domain, string schema, MetadataCheckStatus status)
    {
        var column = new DatabaseColumnMetadata("lab", "events", "ts", schema, type, type, domain, true);
        Assert.Equal(status, RewriteMetadataEvaluator.Evaluate(RewriteTypeRequirement.Timestamp, column).Status);
        Assert.True(RewriteMetadataEvaluator.Evaluate(RewriteTypeRequirement.Timestamp, null).BlocksExecution);
    }

    [Fact]
    public void CombinedRewrite_AppliesAllDateTruncAndArithmeticSteps()
    {
        const string sql = "SELECT * FROM lab.events WHERE date_trunc('month',ts)=DATE '2024-01-01' AND id+10>100 AND date_trunc('day',other_ts)=DATE '2024-02-29'";
        var result = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(sql)!;
        Assert.Equal(3, result.AppliedSteps.Count);
        Assert.DoesNotContain("date_trunc", result.SuggestedSql);
    }

    [Theory]
    [InlineData("missing-service", false)] [InlineData("missing-column", true)]
    [InlineData("timeout", true)] [InlineData("timestamptz", true)] [InlineData("timestamp", true)]
    public async Task DateTruncPreflight_BlocksUnknownOrWrongTypeBeforeExplain(string type, bool hasService)
    {
        const string sql = "SELECT * FROM lab.events WHERE date_trunc('month',ts)=DATE '2024-01-01'";
        var suggestion = Assert.Single(new DateTruncRangeRewriteRule().Suggest(sql));
        // Even a missing requirement in a stored candidate must be regenerated, not trusted.
        suggestion = suggestion with { MetadataRequirement = null };
        var fake = new FakeExplain();
        var service = new SqlRewriteComparisonService(fake, new SqlAnalysisService([]), new PlanAnalysisService([]), hasService ? new FakeMetadata(type) : null);
        var original = RelationalRewriteTests.Original(sql);
        if (type == "timestamp")
        {
            var result = await service.CompareAsync(original, suggestion, RelationalRewriteTests.Options(), "", false);
            Assert.Equal(MetadataCheckStatus.Passed, result.MetadataCheck.Status);
            Assert.Equal(1, fake.Calls);
        }
        else
        {
            await Assert.ThrowsAsync<RewriteMetadataException>(() => service.CompareAsync(original, suggestion, RelationalRewriteTests.Options(), "", false));
            Assert.Equal(0, fake.Calls);
        }
    }
    private sealed class FakeMetadata(string type) : SqlPlanVisualizer.Core.Interfaces.IDatabaseMetadataService
    {
        public Task<DatabaseColumnMetadata?> GetColumnAsync(DatabaseConnectionOptions options, string password, DatabaseColumnReference column, CancellationToken cancellationToken = default)
            => type == "timeout" ? Task.FromException<DatabaseColumnMetadata?>(new TimeoutException()) : Task.FromResult(type == "missing-column" ? null : new DatabaseColumnMetadata("lab", "events", "ts", "pg_catalog", type, type, false, true));
    }
    private sealed class FakeExplain : SqlPlanVisualizer.Core.Interfaces.IDatabaseExplainService
    {
        public int Calls { get; private set; }
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        { Calls++; return Task.FromResult("[{\"Plan\":{\"Node Type\":\"Result\"}}]"); }
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) => GetEstimatedPlanAsync(options, password, sql, cancellationToken);
    }
}
