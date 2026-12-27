using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class AggregationAndStructureRewriteTests
{
    internal static DatabaseTableMetadata[] Tables(bool composite = false) =>
        [RelationalRewriteTests.Table("customers", composite: composite), RelationalRewriteTests.Table("orders")];
    internal static SqlRewriteSuggestion One(string id, string sql, DatabaseTableMetadata[]? tables = null)
    {
        var suggestion = Assert.Single(new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(tables ?? Tables())).Suggest(sql).Where(s => s.RuleId == id));
        Assert.True(new PostgreSqlQueryService().ParseSummary(suggestion.SuggestedSql).IsSuccess, suggestion.SuggestedSql);
        var original = Parser.Parse(sql).Value!.Stmts[0].Stmt.SelectStmt;
        var changed = Parser.Parse(suggestion.SuggestedSql).Value!.Stmts[0].Stmt.SelectStmt;
        Assert.Equal(original.GetOutputColumns().Select(c => c.Name), changed.GetOutputColumns().Select(c => c.Name));
        return suggestion;
    }
    private static void None(string id, string sql, DatabaseTableMetadata[]? tables = null) =>
        Assert.DoesNotContain(new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(tables ?? Tables())).Suggest(sql), s => s.RuleId == id);

    [Theory]
    [InlineData("sum")]
    [InlineData("avg")]
    [InlineData("min")]
    [InlineData("max")]
    [InlineData("count")]
    public void NullCaseBecomesFilter(string function)
    {
        var r = One(AggregateFilterRewriteRule.Id, $"SELECT {function}(CASE WHEN o.id > 1 THEN o.customer_id ELSE NULL END) FROM lab.orders o");
        Assert.Contains("FILTER (WHERE", r.SuggestedSql);
        Assert.DoesNotContain("CASE", r.SuggestedSql);
    }
    [Fact]
    public void DistinctCountKeepsDistinctAndNullSemantics()
    {
        var r = One(AggregateFilterRewriteRule.Id, "SELECT count(DISTINCT CASE WHEN o.id > 1 THEN o.customer_id END) FROM lab.orders o");
        Assert.Contains("count(DISTINCT o.customer_id)", r.SuggestedSql);
    }
    [Theory]
    [InlineData("SELECT sum(CASE WHEN id > 1 THEN customer_id ELSE 0 END) FROM lab.orders")]
    [InlineData("SELECT sum(CASE WHEN random() > 0.5 THEN customer_id END) FROM lab.orders")]
    [InlineData("SELECT sum(CASE WHEN id > 1 THEN customer_id END) OVER () FROM lab.orders")]
    [InlineData("SELECT sum(CASE id WHEN 1 THEN customer_id END) FROM lab.orders")]
    [InlineData("SELECT sum(CASE WHEN id > 1 THEN customer_id WHEN id < 1 THEN 1 END) FROM lab.orders")]
    [InlineData("SELECT array_agg(CASE WHEN id > 1 THEN customer_id END) FROM lab.orders")]
    [InlineData("SELECT min(CASE WHEN true THEN 'x' END)")]
    public void FilterDeclinesDifferentSemantics(string sql) => None(AggregateFilterRewriteRule.Id, sql);

    [Fact]
    public void GroupingUsesWholePrimaryKey()
    {
        var r = One(RedundantGroupByRewriteRule.Id, "SELECT c.id, c.customer_id, c.name, count(*) FROM lab.customers c GROUP BY c.id, c.customer_id, c.name", Tables(true));
        Assert.EndsWith("GROUP BY c.id, c.customer_id", r.SuggestedSql.TrimEnd(';'));
        None(RedundantGroupByRewriteRule.Id, "SELECT c.id, c.name, count(*) FROM lab.customers c GROUP BY c.id, c.name", Tables(true));
    }
    [Theory]
    [InlineData("SELECT c.id, c.name, count(*) FROM lab.customers c GROUP BY 1, 2")]
    [InlineData("SELECT c.id, c.name, grouping(c.name) FROM lab.customers c GROUP BY c.id, c.name")]
    [InlineData("SELECT c.id, c.name FROM lab.customers c GROUP BY ROLLUP(c.id, c.name)")]
    public void GroupingDeclinesSpecialGrouping(string sql) => None(RedundantGroupByRewriteRule.Id, sql);
    [Fact]
    public void InvalidOrDeferredKeyCannotJustifyGroupReduction()
    {
        const string sql = "SELECT id, name, count(*) FROM lab.customers GROUP BY id, name";
        foreach (var t in new[] { RelationalRewriteTests.Table("customers", valid: false), RelationalRewriteTests.Table("customers", deferrable: true) })
            None(RedundantGroupByRewriteRule.Id, sql, [t]);
        Assert.Empty(new RedundantGroupByRewriteRule(null).Suggest(sql));
    }

    [Theory]
    [InlineData("SELECT count(*) FROM (SELECT id FROM lab.orders ORDER BY id) q")]
    [InlineData("SELECT max(id) FROM (SELECT id FROM lab.orders ORDER BY id) q")]
    [InlineData("SELECT id FROM lab.customers WHERE EXISTS (SELECT id FROM lab.orders ORDER BY id)")]
    public void UnusedInnerOrderIsRemoved(string sql) => Assert.DoesNotContain("ORDER BY", One(InnerOrderByRewriteRule.Id, sql).SuggestedSql);
    [Theory]
    [InlineData("SELECT array_agg(id) FROM (SELECT id FROM lab.orders ORDER BY id) q")]
    [InlineData("SELECT count(*) FROM (SELECT id FROM lab.orders ORDER BY id LIMIT 2) q")]
    [InlineData("SELECT count(*) FROM (SELECT id FROM lab.orders ORDER BY id OFFSET 2) q")]
    [InlineData("SELECT count(*) FROM (SELECT id FROM lab.orders ORDER BY id USING >) q")]
    [InlineData("SELECT * FROM (SELECT id FROM lab.orders ORDER BY id) q")]
    [InlineData("SELECT count(*) FROM (SELECT DISTINCT ON (id) id FROM lab.orders ORDER BY id) q")]
    public void OrderConsumedByCallerIsKept(string sql) => None(InnerOrderByRewriteRule.Id, sql);

    [Fact]
    public void CteInliningIsSeparateAlternative()
    {
        var r = One(CteInliningRewriteRule.Id, "WITH x AS MATERIALIZED (SELECT id FROM lab.orders WHERE id > 1) SELECT id FROM x");
        Assert.True(r.IsAlternative);
        Assert.Contains("NOT MATERIALIZED", r.SuggestedSql);
    }
    [Theory]
    [InlineData("WITH x AS MATERIALIZED (SELECT random()) SELECT * FROM x")]
    [InlineData("WITH x AS MATERIALIZED (SELECT 1 / id FROM lab.orders) SELECT * FROM x")]
    [InlineData("WITH RECURSIVE x AS MATERIALIZED (SELECT 1) SELECT * FROM x")]
    [InlineData("WITH x AS MATERIALIZED (SELECT id FROM lab.orders LIMIT 1) SELECT * FROM x")]
    [InlineData("WITH x AS MATERIALIZED (DELETE FROM lab.orders RETURNING id) SELECT * FROM x")]
    public void UnsafeCteIsKept(string sql) => None(CteInliningRewriteRule.Id, sql);

    [Fact]
    public void UnionRequiresDisjointOutputAndUniqueArms()
    {
        const string sql = "SELECT id FROM lab.customers WHERE id = 1 UNION SELECT id FROM lab.customers WHERE id = 2";
        Assert.Contains("UNION ALL", One(UnionAllRewriteRule.Id, sql).SuggestedSql);
        None(UnionAllRewriteRule.Id, sql.Replace("id = 2", "id = 1"));
        None(UnionAllRewriteRule.Id, sql, [RelationalRewriteTests.Table("customers", valid: false)]);
        None(UnionAllRewriteRule.Id, sql.Replace("SELECT id", "SELECT name"));
        None(UnionAllRewriteRule.Id, sql.Replace("id = 1", "id > 1"));
        None(UnionAllRewriteRule.Id, sql.Replace("id = 2", "customer_id = 2"));
    }
    [Fact]
    public void CompositeJoinsAndRowNotInAreSupported()
    {
        const string join = "SELECT DISTINCT c.id, c.customer_id FROM lab.customers c JOIN lab.orders o ON c.id=o.id AND c.customer_id=o.customer_id";
        Assert.Contains("EXISTS", One("DISTINCT_JOIN_EXISTS_REWRITE", join, Tables(true)).SuggestedSql);
        None("DISTINCT_JOIN_EXISTS_REWRITE", join.Replace(" AND ", " OR "), Tables(true));
        const string notIn = "SELECT c.id FROM lab.customers c WHERE (c.id,c.customer_id) NOT IN (SELECT o.id,o.customer_id FROM lab.orders o)";
        Assert.Contains("NOT EXISTS", One("NOT_IN_EXISTS_REWRITE", notIn).SuggestedSql);
        None("NOT_IN_EXISTS_REWRITE", notIn, [Tables()[0], RelationalRewriteTests.Table("orders", nullable: true)]);
    }

    public const string PreAggregate = "SELECT c.id, c.name, count(*), sum(o.customer_id), avg(o.customer_id) FROM lab.customers c JOIN lab.orders o ON c.id=o.customer_id GROUP BY c.id,c.name";
    public const string Scalar = "SELECT c.id, (SELECT count(*) FROM lab.orders o WHERE o.customer_id=c.id) AS total, (SELECT avg(o.id) FROM lab.orders o WHERE o.customer_id=c.id) AS average FROM lab.customers c";
    [Fact]
    public void PreaggregationKeepsAggregatesAndFiltersOrphans()
    {
        var r = One(PreAggregateJoinRewriteRule.Id, PreAggregate);
        Assert.True(r.IsAlternative);
        Assert.True(r.RequiresRelationalMetadata);
        Assert.Contains("EXISTS", r.SuggestedSql);
        Assert.Contains("sum(o.customer_id)", r.SuggestedSql);
        Assert.Contains("GROUP BY o.customer_id", r.SuggestedSql);
        Assert.DoesNotContain("GROUP BY c.", r.SuggestedSql);
    }
    [Fact]
    public void ScalarAggregatesShareOneDerivedTableAndKeepCountZero()
    {
        var r = One(ScalarAggregateJoinRewriteRule.Id, Scalar);
        Assert.True(r.IsAlternative);
        Assert.True(r.RequiresRelationalMetadata);
        Assert.Contains("LEFT JOIN", r.SuggestedSql);
        Assert.Contains("COALESCE", r.SuggestedSql);
        Assert.Single(Parser.Parse(r.SuggestedSql).Value!.Descendants<RangeSubselect>());
        Assert.Equal(2, Parser.Parse(r.SuggestedSql).Value!.Descendants<FuncCall>().Count(f => f.Funcname.Last().String.Sval is "avg" or "count"));
    }
    [Fact]
    public void ScalarAggregatesWithDifferentLocalAliasesShareOneGroup()
    {
        string sql = Scalar.Replace("avg(o.id) FROM lab.orders o WHERE o.customer_id", "avg(other.id) FROM lab.orders other WHERE other.customer_id");
        var r = One(ScalarAggregateJoinRewriteRule.Id, sql);
        Assert.Single(Parser.Parse(r.SuggestedSql).Value!.Descendants<RangeSubselect>());
        Assert.DoesNotContain("other.", r.SuggestedSql);
        Assert.DoesNotContain(Parser.Parse(r.SuggestedSql).Value!.Descendants<SubLink>(), l => l.SubLinkType == SubLinkType.ExprSublink);
    }

    [Fact]
    public void ScalarGeneratedAliasDoesNotShadowInput()
    {
        var r = One(ScalarAggregateJoinRewriteRule.Id, Scalar.Replace("c.", "__spv_aggregate.").Replace("customers c", "customers __spv_aggregate"));
        Assert.Contains("__spv_aggregate_1", r.SuggestedSql);
    }
    [Fact]
    public void AggregationRejectsUnsupportedCardinalityAndTypes()
    {
        None(PreAggregateJoinRewriteRule.Id, PreAggregate.Replace("JOIN", "LEFT JOIN"));
        None(PreAggregateJoinRewriteRule.Id, PreAggregate.Replace("GROUP BY c.id,c.name", "GROUP BY c.name"));
        None(PreAggregateJoinRewriteRule.Id, PreAggregate.Replace("sum(o.customer_id)", "sum(o.customer_id + 1)"));
        None(PreAggregateJoinRewriteRule.Id, PreAggregate, [RelationalRewriteTests.Table("customers", deferrable: true), Tables()[1]]);
        None(PreAggregateJoinRewriteRule.Id, PreAggregate, [Tables()[0], RelationalRewriteTests.Table("orders", type: "float8")]);
        None(ScalarAggregateJoinRewriteRule.Id, Scalar.Replace("avg(o.id)", "array_agg(o.id)"));
        None(ScalarAggregateJoinRewriteRule.Id, Scalar.Replace("o.customer_id=c.id", "o.customer_id>c.id"));
        None(ScalarAggregateJoinRewriteRule.Id, Scalar + " LIMIT 1");
        None(ScalarAggregateJoinRewriteRule.Id, Scalar.Replace("count(*)", "count(DISTINCT o.id)"));
    }
    [Theory]
    [InlineData("SELECT DISTINCT c.name FROM lab.customers c JOIN lab.orders o ON c.id=o.customer_id")]
    [InlineData("WITH x AS (SELECT name FROM lab.customers) SELECT DISTINCT name FROM x")]
    [InlineData("SELECT DISTINCT q.name FROM (SELECT name FROM lab.customers) q")]
    public void ExistingRowNumberAlternativeAlreadySupportsJoinsCtesAndSubqueries(string sql)
        => Assert.True(One(DistinctRowNumberRewriteRule.Id, sql).IsAlternative);
    [Theory]
    [InlineData(RedundantGroupByRewriteRule.Id, "SELECT id,name,count(*) FROM lab.customers GROUP BY id,name")]
    [InlineData(UnionAllRewriteRule.Id, "SELECT id FROM lab.customers WHERE id=1 UNION SELECT id FROM lab.customers WHERE id=2")]
    [InlineData(PreAggregateJoinRewriteRule.Id, PreAggregate)]
    [InlineData(ScalarAggregateJoinRewriteRule.Id, Scalar)]
    public async Task NewMetadataRulesRevalidateBeforeExecution(string id, string sql)
    {
        var suggestion = One(id, sql);
        var fake = new RecordingExplainService("""[{"Plan":{"Node Type":"Result"}}]""");
        var metadata = new RelationalRewriteTests.FakeTables { Items = Tables().ToList() };
        var service = new SqlRewriteComparisonService(fake, new SqlAnalysisService([]), new PlanAnalysisService([]), relationalMetadataService: metadata);
        var comparison = await service.CompareAsync(RelationalRewriteTests.Original(sql), suggestion, RelationalRewriteTests.Options(), "", false);
        Assert.Equal(MetadataCheckStatus.Passed, comparison.MetadataCheck.Status);
        Assert.Equal(1, fake.Calls);
        metadata.Items.Clear();
        await Assert.ThrowsAsync<RewriteMetadataException>(() => service.CompareAsync(RelationalRewriteTests.Original(sql),
            suggestion with { RequiresRelationalMetadata = false }, RelationalRewriteTests.Options(), "", false));
        Assert.Equal(1, fake.Calls);
    }

    [Fact]
    public void FilterRewriteInRoutineKeepsParameterBindingAndCanBeReplayed()
    {
        const string definition = "CREATE FUNCTION lab.filtered(p_min bigint) RETURNS bigint LANGUAGE sql AS $$ SELECT count(CASE WHEN o.id > p_min THEN o.id END) FROM lab.orders o $$";
        var routine = new DatabaseRoutine(1, "lab", "filtered", "f", "p_min bigint");
        var plan = new RoutineOptimizationPlanner().Prepare(new(routine, definition));
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.Equal(AggregateFilterRewriteRule.Id, Assert.Single(plan.Changes).Suggestion.RuleId);
        Assert.Contains("FILTER (WHERE o.id > p_min", plan.ReplacementDefinition);
        Assert.DoesNotContain("$1", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

}
