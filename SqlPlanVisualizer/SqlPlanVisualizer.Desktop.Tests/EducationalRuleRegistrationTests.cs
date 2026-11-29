using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public class EducationalRuleRegistrationTests
{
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
            Assert.NotNull(finding.RuleDefinition);
            Assert.NotEmpty(finding.Brief);
            Assert.NotEmpty(finding.NextStep);
        }
    }
}
