using System.Text.Json;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.PlanRules;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class EducationalRuleExpansionTests
{
    private static List<SqlAnalysisFinding> Findings(string sql)
    {
        var parsed = new PostgreSqlQueryService().ParseSummary(sql);
        Assert.True(parsed.IsSuccess, parsed.ErrorMessage);
        return parsed.Statements.SelectMany(s => new SemanticSafetyRule().Analyze(s)).ToList();
    }

    [Theory]
    [InlineData("SELECT * FROM t WHERE ts BETWEEN '2024-01-01' AND '2024-01-31'", 1)]
    [InlineData("SELECT * FROM t WHERE ts::timestamp BETWEEN DATE '2024-01-01' AND DATE '2024-01-31'", 1)]
    [InlineData("SELECT * FROM t WHERE ts::timestamptz BETWEEN '2024-01-01' AND '2024-03-31'", 1)]
    [InlineData("SELECT * FROM t WHERE ts::date BETWEEN '2024-01-01' AND '2024-01-31'", 0)]
    [InlineData("SELECT * FROM t WHERE ts::text BETWEEN '2024-01-01' AND '2024-01-31'", 0)]
    [InlineData("SELECT * FROM t WHERE ts NOT BETWEEN '2024-01-01' AND '2024-01-31'", 0)]
    [InlineData("SELECT * FROM t WHERE ts BETWEEN '2024-01-01' AND '2024-01-31 12:00'", 0)]
    [InlineData("SELECT * FROM t WHERE ts BETWEEN $1 AND $2", 0)]
    [InlineData("SELECT ts BETWEEN '2024-01-01' AND '2024-01-31' FROM t", 0)]
    [InlineData("SELECT * FROM t WHERE ts BETWEEN '2024-01-01' AND '2024-02-30'", 0)]
    public void DateBoundary_OnlySupportedContexts(string sql, int count) => Assert.Equal(count, Findings(sql).Count);

    [Fact]
    public void DateBoundary_DoesNotInventTypeAndHandlesCalendarBoundary()
    {
        var f = Assert.Single(Findings("SELECT * FROM t WHERE ts BETWEEN '2024-01-01' AND '2024-02-29'"));
        Assert.Contains("típusa ebből az SQL-ből nem igazolt", f.Description);
        Assert.Contains("2024-03-01", f.Recommendation);
        Assert.Contains("megváltoztatja az eredményt", f.Recommendation);
        Assert.Single(Findings("SELECT * FROM t WHERE ts BETWEEN '2024-01-01' AND '9999-12-31'"));
    }

    [Theory]
    [InlineData("SELECT DISTINCT ON (id) id, name FROM t", 1)]
    [InlineData("SELECT DISTINCT ON (id) id, name FROM t ORDER BY id", 1)]
    [InlineData("SELECT DISTINCT ON (id) id, name FROM t ORDER BY id, created DESC", 0)]
    [InlineData("SELECT DISTINCT ON (id) id FROM t", 0)]
    [InlineData("SELECT DISTINCT id, name FROM t", 0)]
    [InlineData("SELECT DISTINCT ON (lower(name)) * FROM t", 0)]
    public void DistinctOn_DoesNotClaimUnprovenUniqueness(string sql, int count) => Assert.Equal(count, Findings(sql).Count);

    [Theory]
    [InlineData("SELECT * FROM a LEFT JOIN b ON a.id=b.id WHERE b.status='paid'", 1)]
    [InlineData("SELECT * FROM a LEFT JOIN b x ON a.id=x.id WHERE a.id>0 AND 'paid'=x.status", 1)]
    [InlineData("SELECT * FROM a LEFT JOIN b ON a.id=b.id AND b.status='paid'", 0)]
    [InlineData("SELECT * FROM a LEFT JOIN b ON a.id=b.id WHERE b.status='paid' OR b.id IS NULL", 0)]
    [InlineData("SELECT * FROM a LEFT JOIN b ON a.id=b.id WHERE b.status IS NULL", 0)]
    [InlineData("SELECT * FROM a LEFT JOIN b ON a.id=b.id WHERE status='paid'", 0)]
    [InlineData("SELECT * FROM a JOIN b ON a.id=b.id WHERE b.status='paid'", 0)]
    [InlineData("SELECT * FROM a LEFT JOIN b ON a.id=b.id WHERE EXISTS(SELECT 1 FROM c b WHERE b.status='paid')", 0)]
    [InlineData("SELECT * FROM a LEFT JOIN b ON a.id=b.id WHERE NOT (b.status='paid')", 0)]
    public void LeftJoin_RespectsScopeAndNullPreservingAlternatives(string sql, int count) => Assert.Equal(count, Findings(sql).Count);

    [Fact]
    public void StatementAndSourceOffsetsSurviveCollection()
    {
        var f = Assert.Single(Findings("SELECT 1; SELECT DISTINCT ON (id) id, name FROM t"));
        Assert.Equal(2, f.StatementIndex);
        Assert.True(f.SourceOffset > 10);
        Assert.NotNull(f.RuleDefinition);
        Assert.NotEmpty(f.Brief);
    }

    private static PlanNode Cte(double? loops = 2, double? rows = 100, double removed = 6000)
    {
        var n = new PlanNode { NodeType = "CTE Scan", ActualLoops = loops, ActualRows = rows };
        n.AdditionalProperties["CTE Name"] = JsonSerializer.SerializeToElement("recent");
        n.AdditionalProperties["Filter"] = JsonSerializer.SerializeToElement("(id = 1)");
        n.AdditionalProperties["Rows Removed by Filter"] = JsonSerializer.SerializeToElement(removed);
        return n;
    }

    [Fact]
    public void Cte_IsOneSpecializedFindingWithMeasuredEvidence()
    {
        var node = Cte();
        var f = Assert.Single(new HighFilterRemovalRule(10000, .8).Analyze(node));
        Assert.Equal("CTE_LATE_FILTER", f.RuleId);
        Assert.Equal(12000, f.Assessment!.Evidence[0].Value);
        Assert.Contains("PostgreSQL 12", f.Recommendation);
        Assert.Contains("nem bizonyítja", f.Recommendation);
        node.NodeType = "Seq Scan";
        Assert.Equal("HIGH_FILTER_REMOVAL", Assert.Single(new HighFilterRemovalRule(10000, .8).Analyze(node)).RuleId);
    }

    [Theory]
    [InlineData(null, 100d, 6000)]
    [InlineData(0d, 100d, 6000)]
    [InlineData(1d, 100d, 6000)]
    [InlineData(2d, 20000d, 6000)]
    [InlineData(2d, null, 6000)]
    [InlineData(2d, -1d, 6000)]
    public void Cte_NoEvidenceOrSmallEffectDoesNotWarn(double? loops, double? rows, double removed)
        => Assert.Empty(new HighFilterRemovalRule(10000, .8).Analyze(Cte(loops, rows, removed)));

    private static DatabaseIndexMetadata Index(string method = "gin", string extension = "pg_trgm", bool valid = true, string? predicate = null) => new()
    {
        Name = "search_index",
        Method = method,
        IsValid = valid,
        IsReady = true,
        IsLive = true,
        Predicate = predicate,
        Elements = [new() { Position = 1, Column = "name", OperatorClassName = method == "gin" ? "gin_trgm_ops" : "gist_trgm_ops", OperatorClassExtension = extension }]
    };
    private static List<IndexObservation> Trigram(string sql, DatabaseIndexMetadata? index = null, PlanNode? plan = null)
    {
        var table = new DatabaseTableMetadata { Schema = "public", Table = "people", Extensions = ["pg_trgm"], Indexes = index is null ? [] : [index] }
            .WithResolvedReferences([new(null, "people")]);
        return IndexMetadataAnalysisService.Evaluate(table, sql, plan ?? new()).Where(o => o.RuleId == "TRIGRAM_SEARCH_CANDIDATE").ToList();
    }

    [Theory]
    [InlineData("SELECT * FROM people WHERE name LIKE '%anna%'", 1)]
    [InlineData("SELECT * FROM people p WHERE p.name ILIKE '%anna%'", 1)]
    [InlineData("SELECT * FROM people WHERE name LIKE '%ab%'", 1)]
    [InlineData("SELECT * FROM people WHERE name LIKE 'anna%'", 0)]
    [InlineData("SELECT * FROM people WHERE name NOT LIKE '%anna%'", 0)]
    [InlineData("SELECT * FROM people WHERE lower(name) LIKE '%anna%'", 0)]
    [InlineData("SELECT * FROM people WHERE name LIKE $1", 0)]
    [InlineData("SELECT * FROM people WHERE name LIKE '%anna%' ESCAPE '!'", 0)]
    [InlineData("SELECT * FROM people p WHERE other.name LIKE '%anna%'", 0)]
    public void Trigram_OnlyMatchesSupportedExpression(string sql, int count) => Assert.Equal(count, Trigram(sql).Count);

    [Fact]
    public void Trigram_UnqualifiedTableWithoutResolutionDoesNotBorrowMetadata()
    {
        var table = new DatabaseTableMetadata { Schema = "public", Table = "people", Extensions = ["pg_trgm"], Indexes = [Index()] };
        var observations = IndexMetadataAnalysisService.Evaluate(table, "SELECT * FROM people WHERE name LIKE '%anna%'", new());
        Assert.DoesNotContain(observations, o => o.RuleId == "TRIGRAM_SEARCH_CANDIDATE");
    }

    [Theory]
    [InlineData("gin")]
    [InlineData("gist")]
    public void Trigram_ConfirmsOperatorClassOwnershipAndExplainsPartialIndex(string method)
    {
        var plan = new PlanNode { NodeType = "Index Scan", RelationName = "people" };
        plan.AdditionalProperties["Schema"] = JsonSerializer.SerializeToElement("public");
        plan.AdditionalProperties["Index Name"] = JsonSerializer.SerializeToElement("search_index");
        var f = Assert.Single(Trigram("SELECT * FROM people WHERE name LIKE '%anna%'", Index(method, predicate: "active"), plan));
        Assert.Contains("részleges", f.Description);
        Assert.Contains("nem bizonyít tényleges futást", f.Description);
        Assert.Equal(1, f.Assessment!.Evidence.Last().Value);
        Assert.Equal(0, Assert.Single(Trigram("SELECT * FROM people WHERE name LIKE '%anna%'", Index(method, "other"))).Assessment!.Evidence.Last().Value);
        Assert.Equal(0, Assert.Single(Trigram("SELECT * FROM people WHERE name LIKE '%anna%'", Index(method, valid: false))).Assessment!.Evidence.Last().Value);
    }

    [Fact]
    public void ShortPatternDoesNotPromiseAnIndexBenefit()
        => Assert.Contains("konzervatív előszűrés", Assert.Single(Trigram("SELECT * FROM people WHERE name LIKE '%ab%'")).Description);

    [Theory]
    [InlineData(9.99, 20, 0, 0)]
    [InlineData(10, 30, 0, 1)]
    [InlineData(10, 31, 0, 0)]
    [InlineData(0, 50, 10, 1)]
    [InlineData(0, 51, 10, 0)]
    [InlineData(0, 20, 21, 0)]
    public void Timing_RequiresAbsoluteAndRelativeThreshold(double planning, double execution, double jit, int count)
        => Assert.Equal(count, PlanTimingAnalysis.Analyze(new(1, new())
        {
            PlanningTime = planning,
            ExecutionTime = execution,
            JitTime = jit
        }).Count());
}
