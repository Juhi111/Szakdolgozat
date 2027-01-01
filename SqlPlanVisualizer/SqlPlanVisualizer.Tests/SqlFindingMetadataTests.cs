using System.Text.Json;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class SqlFindingMetadataTests
{
    private static CombinedAnalysisResult Analyze(string sql)
    {
        var parsed = new PostgreSqlQueryService().ParseSummary(sql);
        var findings = new SqlAnalysisService([new FunctionOnColumnRule(), new NotInSubqueryRule(), new DistinctRule(), new LimitWithoutOrderRule()]).Analyze(parsed.Statements);
        var original = RelationalRewriteTests.Original(sql);
        return new(original.Pair, findings, []);
    }

    private static IndexMetadataReport Report(CombinedAnalysisResult result, params DatabaseTableMetadata[] tables) => new(DateTimeOffset.UtcNow, "teszt",
        tables.Select(t => new TableIndexReport(t, IndexMetadataAnalysisService.Evaluate(t, result.Pair.Plan.Origin!.SqlText!, result.Pair.Plan.Root)
            .Concat(SqlFindingMetadataEvaluator.Evaluate(t, result)).ToArray())).ToArray(), []);

    [Fact]
    public async Task LiveLoad_LinksExpressionIndexOnlyToItsExactFunctionOccurrence()
    {
        const string sql = "SELECT c.id FROM lab.customers c WHERE lower(c.name)='a' OR upper(c.name)='B'";
        var result = Analyze(sql);
        var table = RelationalRewriteTests.Table("customers");
        table.Indexes.Add(new() { Name = "idx_lower", IsValid = true, IsReady = true, IsLive = true, Method = "btree", Elements = [new() { Position = 1, Definition = "lower(name)" }] });
        var source = new RelationalRewriteTests.FakeTables { Items = [table] };
        result.SetDatabaseMetadata(await new IndexMetadataAnalysisService(source).LoadAsync(result, RelationalRewriteTests.Options(), ""));

        var lower = result.SqlFindings.Single(f => f.SourceOffset == sql.IndexOf("lower", StringComparison.Ordinal));
        var upper = result.SqlFindings.Single(f => f.SourceOffset == sql.IndexOf("upper", StringComparison.Ordinal));
        Assert.Contains(result.GetSqlFindingAssessment(lower)!.Evidence, e => e.Source == EvidenceSource.DatabaseMetadata && e.Detail.Contains("idx_lower"));
        Assert.DoesNotContain(result.GetSqlFindingAssessment(upper)!.Evidence, e => e.Detail.Contains("idx_lower"));
        Assert.All(result.SqlFindings, f => Assert.DoesNotContain(f.Assessment!.Evidence, e => e.Source == EvidenceSource.DatabaseMetadata));
        Assert.Equal(EvidenceConfidence.Observation, result.GetSqlFindingAssessment(lower)!.Confidence);
    }

    [Fact]
    public async Task SameFindingSharedByTwoResults_DoesNotInheritOtherResultsMetadata()
    {
        var measured = Analyze(RelationalRewriteTests.NotIn);
        var other = new CombinedAnalysisResult(measured.Pair, measured.SqlFindings, []);
        var source = new RelationalRewriteTests.FakeTables { Items = [RelationalRewriteTests.Table("customers"), RelationalRewriteTests.Table("orders", nullable: true)] };
        measured.SetDatabaseMetadata(await new IndexMetadataAnalysisService(source).LoadAsync(measured, RelationalRewriteTests.Options(), ""));
        var finding = Assert.Single(measured.SqlFindings);
        var evidence = measured.GetSqlFindingAssessment(finding)!.Evidence.Where(e => e.Source == EvidenceSource.DatabaseMetadata).ToArray();
        Assert.Equal(2, evidence.Length);
        Assert.Contains(evidence, e => e.Detail.Contains("lab.customers.id") && e.Detail.Contains("NULL tiltott"));
        Assert.Contains(evidence, e => e.Detail.Contains("lab.orders.customer_id") && e.Detail.Contains("megenged NULL-t"));
        Assert.DoesNotContain(other.GetSqlFindingAssessment(finding)!.Evidence, e => e.Source == EvidenceSource.DatabaseMetadata);
        measured.SetIndexAssessment(new(DateTimeOffset.UtcNow, "új lekérés", [], []));
        Assert.DoesNotContain(measured.GetSqlFindingAssessment(finding)!.Evidence, e => e.Source == EvidenceSource.DatabaseMetadata);
    }

    [Fact]
    public void MetadataForAnotherSchemaOrMissingSourcePosition_IsNotAttached()
    {
        var result = Analyze(RelationalRewriteTests.NotIn);
        var wrong = RelationalRewriteTests.Table("customers", schema: "elsewhere");
        Assert.Empty(SqlFindingMetadataEvaluator.Evaluate(wrong, result));
        result.SqlFindings[0].SourceOffset = null;
        Assert.Empty(SqlFindingMetadataEvaluator.Evaluate(RelationalRewriteTests.Table("customers"), result));
    }

    [Theory]
    [InlineData("SELECT DISTINCT c.id, c.customer_id FROM lab.customers c", true)]
    [InlineData("SELECT DISTINCT c.id FROM lab.customers c", false)]
    [InlineData("SELECT DISTINCT c.id, c.customer_id FROM lab.customers c JOIN lab.orders o ON o.id=c.id", false)]
    [InlineData("SELECT DISTINCT c.id+0, c.customer_id FROM lab.customers c", false)]
    public void Distinct_OnlyLinksFullKeyOfDirectSingleTable(string sql, bool matched)
    {
        var result = Analyze(sql);
        var linked = SqlFindingMetadataEvaluator.Evaluate(RelationalRewriteTests.Table("customers", composite: true), result);
        Assert.Equal(matched, linked.Any(o => o.RelatedSqlRuleId == "DISTINCT_USAGE"));
    }

    [Theory]
    [InlineData("WITH customers AS (SELECT id FROM lab.orders) SELECT id FROM customers WHERE id NOT IN (SELECT id FROM lab.orders)")]
    [InlineData("SELECT c.id FROM lab.customers c WHERE EXISTS (SELECT 1 FROM lab.orders c WHERE c.id NOT IN (SELECT id FROM lab.orders))")]
    [InlineData("SELECT c.key FROM lab.customers c(key) WHERE c.key NOT IN (SELECT id FROM lab.orders)")]
    public void AmbiguousOrNestedScopes_DoNotBorrowOuterTableMetadata(string sql)
    {
        Assert.Empty(SqlFindingMetadataEvaluator.Evaluate(RelationalRewriteTests.Table("customers"), Analyze(sql)));
    }

    [Fact]
    public void UnqualifiedReference_NeedsExactResolutionEvidence()
    {
        var result = Analyze("SELECT c.id FROM customers c WHERE lower(c.name)='a'");
        var table = RelationalRewriteTests.Table("customers");
        Assert.DoesNotContain(IndexMetadataAnalysisService.Evaluate(table, result.Pair.Plan.Origin!.SqlText!, result.Pair.Plan.Root), o => o.RelatedSqlRuleId is not null);
        var resolved = table.WithResolvedReferences([new(null, "customers")]);
        Assert.Contains(IndexMetadataAnalysisService.Evaluate(resolved, result.Pair.Plan.Origin.SqlText!, result.Pair.Plan.Root), o => o.RelatedSqlRuleId == "FUNCTION_ON_COLUMN");
    }

    [Fact]
    public void Snapshot_RoundTripsExactLinksAndKeepsLegacyItemsUnlinked()
    {
        var result = Analyze(RelationalRewriteTests.NotIn);
        var snapshot = IndexAssessmentSnapshot.Capture(Report(result, RelationalRewriteTests.Table("customers")));
        var restored = JsonSerializer.Deserialize<IndexAssessmentSnapshot>(JsonSerializer.Serialize(snapshot))!;
        Assert.Equal(snapshot.Items, restored.Items);
        result.SetIndexAssessment(restored);
        Assert.Contains(result.GetSqlFindingAssessment(result.SqlFindings[0])!.Evidence, e => e.Source == EvidenceSource.DatabaseMetadata);
        result.SetIndexAssessment(new(DateTimeOffset.UtcNow, "régi bejegyzés", [new("lab.customers", "Régi", "Nem azonosított előfordulás")], []));
        Assert.DoesNotContain(result.GetSqlFindingAssessment(result.SqlFindings[0])!.Evidence, e => e.Source == EvidenceSource.DatabaseMetadata);
    }

    [Fact]
    public void DistinctAndTopLevelLimit_AreInformationalAndExistsLimitStaysSilent()
    {
        Assert.Equal(RuleCategory.Information, RuleCatalog.Find("DISTINCT_USAGE")!.Category);
        Assert.Equal(RuleCategory.Information, RuleCatalog.Find("LIMIT_WITHOUT_ORDER")!.Category);
        Assert.DoesNotContain(Analyze("SELECT c.id FROM lab.customers c WHERE EXISTS (SELECT 1 FROM lab.orders LIMIT 1)").SqlFindings, f => f.RuleId == "LIMIT_WITHOUT_ORDER");
    }
}
