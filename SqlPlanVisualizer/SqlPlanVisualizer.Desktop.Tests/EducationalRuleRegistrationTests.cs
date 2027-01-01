using System.Text.Json;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public class EducationalRuleRegistrationTests
{
    [Fact]
    public async Task ProductionWorkflowUsesConfiguredSqlAndPlanRules()
    {
        var services = AnalysisServiceFactory.Create(new AppSettings
        {
            SqlAnalysis = new SqlAnalysisSettings { LargeOffsetThreshold = 10000 },
            PlanAnalysis = new PlanAnalysisSettings
            {
                RowEstimateMismatch = new() { RatioThreshold = 10, DifferenceThreshold = 1000 },
                HighFilterRemoval = new() { MinimumRemovedRows = 1000, RemovalRatioThreshold = 0.9 },
                HighHeapFetches = new() { MinimumHeapFetches = 1000 },
                RepeatedSequentialScan = new() { MinimumLoops = 10, MinimumExaminedRows = 1000 },
                LargeSortForLimit = new() { MinimumInputRows = 1000, InputOutputRatioThreshold = 10 }
            }
        });
        var sql = await services.Workflow.AnalyzeSqlAsync("""
            SELECT (SELECT count(*) FROM lab.events e WHERE e.customer_id=c.id)
            FROM lab.customers c WHERE date_trunc('month',c.created_at)=DATE '2024-01-01'
                AND c.id IN (1) OFFSET 20000
            """);
        Assert.True(sql.Summary.IsSuccess);
        foreach (var rule in new[] { "SINGLETON_IN", "DATE_TRUNC_IN_PREDICATE", "CORRELATED_SCALAR_SUBQUERY", "LARGE_OFFSET" })
            Assert.Contains(sql.Findings, finding => finding.RuleId == rule);
        var smallOffset = await services.Workflow.AnalyzeSqlAsync("SELECT id FROM customers OFFSET 5000");
        Assert.DoesNotContain(smallOffset.Findings, finding => finding.RuleId == "LARGE_OFFSET");

        var join = new PlanNode { NodeType = "Nested Loop", ActualLoops = 1 };
        join.AdditionalProperties["Rows Removed by Join Filter"] = JsonSerializer.SerializeToElement(10000);
        var findings = await services.Workflow.AnalyzePlansAsync([new(1, join)]);
        Assert.Contains(findings, finding => finding.RuleId == "HIGH_JOIN_FILTER_REMOVAL");
        join.AdditionalProperties["Rows Removed by Join Filter"] = JsonSerializer.SerializeToElement(500);
        findings = await services.Workflow.AnalyzePlansAsync([new(1, join)]);
        Assert.DoesNotContain(findings, finding => finding.RuleId == "HIGH_JOIN_FILTER_REMOVAL");
    }

    [Fact]
    public void ProductionFactoryIncludesSemanticObservations()
    {
        var summary = new PostgreSqlQueryService().ParseSummary("""
            SELECT DISTINCT ON (a.id) a.id, b.status FROM a LEFT JOIN b ON a.id=b.id
            WHERE b.status='paid' AND a.ts BETWEEN '2024-01-01' AND '2024-01-31'
            """);
        Assert.True(summary.IsSuccess);
        var findings = AnalysisServiceFactory.CreateSqlAnalysisService(AppSettingsLoader.Load()).Analyze(summary.Statements);
        foreach (var id in new[] { "TIMESTAMP_BETWEEN_BOUNDARY", "LEFT_JOIN_NULL_REJECTING_FILTER", "DISTINCT_ON_NO_TIEBREAKER" })
        {
            var finding = Assert.Single(findings.Where(f => f.RuleId == id));
            Assert.NotNull(RuleCatalog.Find(finding.RuleId));
            Assert.NotEmpty(finding.Brief);
            Assert.NotEmpty(finding.NextStep);
        }
    }
}
