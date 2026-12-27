using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class PredicateAndExistenceRewriteTests
{
    private static void None(string id, string sql, DatabaseTableMetadata[]? tables = null) =>
        Assert.DoesNotContain(new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(tables ?? AggregationAndStructureRewriteTests.Tables())).Suggest(sql), s => s.RuleId == id);

    [Theory]
    [InlineData("> 0", false)]
    [InlineData("<> 0", false)]
    [InlineData(">= 1", false)]
    [InlineData("= 0", true)]
    [InlineData("<= 0", true)]
    [InlineData("< 1", true)]
    public void CountColumnExcludesNullDatumAndPreservesCorrelation(string comparison, bool negate)
    {
        var r = AggregationAndStructureRewriteTests.One("COUNT_EXISTENCE_REWRITE", $"SELECT c.id FROM lab.customers c WHERE (SELECT count(o.customer_id) FROM lab.orders o WHERE o.customer_id=c.id) {comparison}");
        Assert.Contains("o.customer_id IS DISTINCT FROM NULL", r.SuggestedSql);
        Assert.Contains("o.customer_id = c.id", r.SuggestedSql);
        Assert.Equal(negate, r.SuggestedSql.Contains("NOT EXISTS"));
    }
    [Fact]
    public void CountSchemaQualifiedAndReversedComparisonAreSupported()
    {
        var r = AggregationAndStructureRewriteTests.One("COUNT_EXISTENCE_REWRITE", "SELECT 1 WHERE 0 < (SELECT count(lab.orders.customer_id) FROM lab.orders)");
        Assert.Contains("lab.orders.customer_id IS DISTINCT FROM NULL", r.SuggestedSql);
    }
    [Theory]
    [InlineData("SELECT count(c.id) FROM lab.orders o")]
    [InlineData("SELECT count(customer_id) FROM lab.orders o")]
    [InlineData("SELECT count(o.customer_id + 1) FROM lab.orders o")]
    [InlineData("SELECT count(DISTINCT o.customer_id) FROM lab.orders o")]
    [InlineData("SELECT count(o.customer_id) FILTER (WHERE o.id>1) FROM lab.orders o")]
    [InlineData("SELECT count(o.customer_id) FROM lab.orders o GROUP BY o.id")]
    [InlineData("SELECT count(o.customer_id) FROM lab.orders o LIMIT 1")]
    public void CountDeclinesOuterOrUnsupportedArgument(string subquery) => None("COUNT_EXISTENCE_REWRITE", $"SELECT c.id FROM lab.customers c WHERE ({subquery}) > 0");

    [Theory]
    [InlineData("COALESCE(o.customer_id, 0) > 1")]
    [InlineData("1 < COALESCE(o.customer_id, 0)")]
    [InlineData("COALESCE(o.customer_id, 0) = 1")]
    [InlineData("COALESCE(o.customer_id, 0) <> 0")]
    [InlineData("COALESCE(o.customer_id, 0) < -1")]
    public void CoalesceDropsOnlyNullRejectingFallback(string predicate)
    {
        var r = AggregationAndStructureRewriteTests.One(CoalesceFilterRewriteRule.Id, "SELECT o.id FROM lab.orders o WHERE " + predicate);
        Assert.DoesNotContain("COALESCE", r.SuggestedSql);
    }
    [Theory]
    [InlineData("SELECT id FROM lab.orders WHERE COALESCE(customer_id,0)=0")]
    [InlineData("SELECT id FROM lab.orders WHERE NOT(COALESCE(customer_id,0)>1)")]
    [InlineData("SELECT id FROM lab.orders WHERE COALESCE(customer_id,0)>1 OR id=1")]
    [InlineData("SELECT COALESCE(customer_id,0)>1 FROM lab.orders")]
    [InlineData("SELECT id FROM lab.orders WHERE COALESCE(customer_id,0,1)>1")]
    [InlineData("SELECT id FROM lab.orders WHERE COALESCE(customer_id,0)>$1")]
    public void CoalesceKeepsUnknownAndFallbackMatches(string sql) => None(CoalesceFilterRewriteRule.Id, sql);

    [Theory]
    [InlineData("o.customer_id IN (1,2,3) AND customer_id IN (2,3,4)", "o.customer_id IN (2, 3)")]
    [InlineData("o.customer_id IN (1,2) AND o.customer_id IN (3,4)", "false")]
    [InlineData("o.customer_id IN (-1,2,2) AND o.customer_id IN (-1,2) AND o.customer_id IN (-1,3)", "o.customer_id IN (-1)")]
    public void InListsIntersectAcrossAllConjuncts(string predicate, string expected)
    {
        var r = AggregationAndStructureRewriteTests.One(MergeInRewriteRule.Id, "SELECT o.id FROM lab.orders o WHERE o.id>0 AND " + predicate);
        Assert.Contains(expected, r.SuggestedSql);
        Assert.Contains("o.id > 0", r.SuggestedSql);
    }
    [Theory]
    [InlineData("SELECT id FROM lab.orders WHERE id IN (1,2) OR id IN (2,3)")]
    [InlineData("SELECT id FROM lab.orders WHERE NOT(id IN (1,2) AND id IN (3,4))")]
    [InlineData("SELECT id IN (1,2) AND id IN (3,4) FROM lab.orders")]
    [InlineData("SELECT id FROM lab.orders WHERE id IN (1,NULL) AND id IN (2,3)")]
    [InlineData("SELECT id FROM lab.orders WHERE id NOT IN (1,2) AND id IN (2,3)")]
    [InlineData("SELECT id FROM lab.orders WHERE id IN (1,2) AND customer_id IN (2,3)")]
    [InlineData("SELECT id FROM lab.orders WHERE id IN (1,2) AND id IN ($1,3)")]
    public void InListsKeepThreeValuedAndDynamicExpressions(string sql) => None(MergeInRewriteRule.Id, sql);

    [Theory]
    [InlineData(CoalesceFilterRewriteRule.Id, "SELECT id FROM lab.orders WHERE COALESCE(customer_id,0)>1")]
    [InlineData(MergeInRewriteRule.Id, "SELECT id FROM lab.orders WHERE customer_id IN (1,2) AND customer_id IN (2,3)")]
    [InlineData(LeftJoinInnerRewriteRule.Id, "SELECT c.id FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id WHERE o.id>0")]
    public async Task MetadataRulesDeclineUnverifiedTypesAndRevalidateBeforeExecution(string id, string sql)
    {
        None(id, sql, []);
        None(id, sql, [RelationalRewriteTests.Table("customers"), RelationalRewriteTests.Table("orders", type: "float8")]);
        None(id, sql, [RelationalRewriteTests.Table("customers"), RelationalRewriteTests.Table("orders", rls: true)]);
        var suggestion = AggregationAndStructureRewriteTests.One(id, sql);
        var fake = new RecordingExplainService("""[{"Plan":{"Node Type":"Result"}}]""");
        var metadata = new RelationalRewriteTests.FakeTables { Items = AggregationAndStructureRewriteTests.Tables().ToList() };
        var service = new SqlRewriteComparisonService(fake, new SqlAnalysisService([]), new PlanAnalysisService([]), relationalMetadataService: metadata);
        await service.CompareAsync(RelationalRewriteTests.Original(sql), suggestion, RelationalRewriteTests.Options(), "", false);
        metadata.Items.Clear();
        await Assert.ThrowsAsync<RewriteMetadataException>(() => service.CompareAsync(RelationalRewriteTests.Original(sql), suggestion with { RequiresRelationalMetadata = false }, RelationalRewriteTests.Options(), "", false));
        Assert.Equal(1, fake.Calls);
    }
    [Fact]
    public void GroupedDistinctNeedsAllGroupingKeysInOutput()
    {
        var r = AggregationAndStructureRewriteTests.One(GroupedDistinctRewriteRule.Id, "SELECT DISTINCT customer_id, name, count(*) FROM lab.orders GROUP BY customer_id,name");
        Assert.Empty(Parser.Parse(r.SuggestedSql).Value!.Stmts[0].Stmt.SelectStmt.DistinctClause);
    }
    [Theory]
    [InlineData("SELECT DISTINCT count(*) FROM lab.orders GROUP BY customer_id")]
    [InlineData("SELECT DISTINCT name FROM lab.orders GROUP BY customer_id,name")]
    [InlineData("SELECT DISTINCT customer_id FROM lab.orders GROUP BY ROLLUP(customer_id)")]
    [InlineData("SELECT DISTINCT ON(customer_id) customer_id FROM lab.orders GROUP BY customer_id")]
    [InlineData("SELECT DISTINCT customer_id,generate_series(1,2) FROM lab.orders GROUP BY customer_id")]
    [InlineData("SELECT DISTINCT customer_id,random() FROM lab.orders GROUP BY customer_id")]
    [InlineData("SELECT DISTINCT customer_id FROM lab.orders GROUP BY 1")]
    public void GroupedDistinctDeclinesAmbiguousOrMultiplicityChangingOutput(string sql) => None(GroupedDistinctRewriteRule.Id, sql);

    [Theory]
    [InlineData("SELECT DISTINCT o.id FROM lab.orders o ORDER BY o.id LIMIT 2")]
    [InlineData("SELECT * FROM lab.orders")]
    [InlineData("SELECT 42 FROM lab.orders LIMIT 1")]
    [InlineData("SELECT id FROM lab.orders ORDER BY id FETCH FIRST 2 ROWS WITH TIES")]
    public void ExistsKeepsOnlyExistence(string subquery)
    {
        var r = AggregationAndStructureRewriteTests.One(ExistsSimplificationRewriteRule.Id, $"SELECT 1 WHERE NOT EXISTS({subquery})");
        var s = Assert.Single(Parser.Parse(r.SuggestedSql).Value!.Descendants<SubLink>()).Subselect.SelectStmt;
        Assert.Empty(s.DistinctClause); Assert.Empty(s.SortClause); Assert.Null(s.LimitCount);
        Assert.Equal(1, Assert.Single(s.TargetList).ResTarget.Val.AConst.Ival.Ival);
        Assert.Contains("NOT EXISTS", r.SuggestedSql);
    }
    [Theory]
    [InlineData("SELECT count(*) FROM lab.orders")]
    [InlineData("SELECT id FROM lab.orders LIMIT 0")]
    [InlineData("SELECT id FROM lab.orders LIMIT $1")]
    [InlineData("SELECT id FROM lab.orders LIMIT 2 OFFSET 1")]
    [InlineData("SELECT DISTINCT ON(id) id FROM lab.orders ORDER BY id")]
    [InlineData("SELECT generate_series(1,0) FROM lab.orders")]
    [InlineData("SELECT id FROM lab.orders FOR UPDATE")]
    [InlineData("SELECT id FROM lab.orders UNION SELECT id FROM lab.customers")]
    [InlineData("SELECT id FROM lab.orders GROUP BY id")]
    [InlineData("SELECT 1 FROM lab.orders")]
    public void ExistsLeavesCardinalitySensitiveAndAlreadySimpleCases(string subquery) => None(ExistsSimplificationRewriteRule.Id, $"SELECT 1 WHERE EXISTS({subquery})");

    [Fact]
    public void InnerJoinPreservesWhereAndProjection()
    {
        var r = AggregationAndStructureRewriteTests.One(LeftJoinInnerRewriteRule.Id, "SELECT c.id,o.name FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id WHERE o.id>1 AND c.id>0");
        Assert.DoesNotContain("LEFT JOIN", r.SuggestedSql);
        Assert.Contains("WHERE o.id > 1 AND c.id > 0", r.SuggestedSql);
    }
    [Theory]
    [InlineData("o.id IS NULL")]
    [InlineData("o.id>1 OR o.id IS NULL")]
    [InlineData("o.id>1 OR c.id>1")]
    [InlineData("COALESCE(o.id,1)=1")]
    [InlineData("o.id OPERATOR(custom.>) 1")]
    [InlineData("c.id>1")]
    public void InnerJoinDeclinesNullAcceptingOrUnknownFilter(string predicate) => None(LeftJoinInnerRewriteRule.Id,
        "SELECT c.id FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id WHERE " + predicate);

    [Theory]
    [InlineData("SELECT count(CASE WHEN id>1 THEN 1 ELSE 0 END) FROM t", "COUNT_CASE_NON_NULL", 1)]
    [InlineData("SELECT count(CASE id WHEN 1 THEN 'a' WHEN 2 THEN 'b' ELSE 'c' END) FROM t", "COUNT_CASE_NON_NULL", 1)]
    [InlineData("SELECT count(CASE WHEN id>1 THEN 1 END) FROM t", "COUNT_CASE_NON_NULL", 0)]
    [InlineData("SELECT count(CASE WHEN id>1 THEN 1 ELSE NULL END) FROM t", "COUNT_CASE_NON_NULL", 0)]
    [InlineData("SELECT count(CASE WHEN id>1 THEN 1 ELSE id END) FROM t", "COUNT_CASE_NON_NULL", 0)]
    [InlineData("SELECT count(DISTINCT CASE WHEN id>1 THEN 1 ELSE 0 END) FROM t", "COUNT_CASE_NON_NULL", 0)]
    [InlineData("SELECT array_agg(id) FROM t", "UNORDERED_AGGREGATE", 1)]
    [InlineData("SELECT string_agg(name, ',') FROM t", "UNORDERED_AGGREGATE", 1)]
    [InlineData("SELECT array_agg(id ORDER BY id) FROM t", "UNORDERED_AGGREGATE", 0)]
    [InlineData("SELECT string_agg(name, ',' ORDER BY id) FROM t", "UNORDERED_AGGREGATE", 0)]
    [InlineData("SELECT array_agg(id) OVER (ORDER BY id) FROM t", "UNORDERED_AGGREGATE", 0)]
    [InlineData("SELECT array_agg(id) OVER w FROM t WINDOW w AS (ORDER BY id)", "UNORDERED_AGGREGATE", 0)]
    [InlineData("SELECT array_agg(id) FROM (SELECT id FROM t ORDER BY id) q", "UNORDERED_AGGREGATE", 1)]
    public void DiagnosticsRemainObservationsAndRespectNullAndOrder(string sql, string id, int expected)
    {
        var parsed = new PostgreSqlQueryService().ParseSummary(sql);
        Assert.True(parsed.IsSuccess, parsed.ErrorMessage);
        var findings = parsed.Statements.SelectMany(s => new SemanticSafetyRule().Analyze(s)).Where(f => f.RuleId == id).ToList();
        Assert.Equal(expected, findings.Count);
        Assert.All(findings, f => { Assert.NotNull(f.RuleDefinition); Assert.NotEmpty(f.Brief); Assert.True(f.SourceOffset >= 0); });
        Assert.DoesNotContain(new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).Suggest(sql), s => s.RuleId == id);
    }
    [Theory]
    [InlineData("SELECT count(o.id) FROM lab.orders o WHERE o.id::integer>1")]
    [InlineData("SELECT count(o.id) FROM lab.orders o WHERE o.id>$1::custom.number")]
    public void CountDoesNotTreatArbitraryCastsAsParameterAnnotations(string subquery) => None("COUNT_EXISTENCE_REWRITE", $"SELECT 1 WHERE ({subquery})>0");

    [Theory]
    [InlineData("sql", "SELECT c.id FROM lab.customers c WHERE EXISTS(SELECT DISTINCT o.id FROM lab.orders o WHERE o.customer_id=c.id AND o.id>p_min ORDER BY o.id LIMIT 1)")]
    [InlineData("plpgsql", "BEGIN RETURN QUERY SELECT c.id FROM lab.customers c WHERE EXISTS(SELECT DISTINCT o.id FROM lab.orders o WHERE o.customer_id=c.id AND o.id>p_min ORDER BY o.id LIMIT 1); END;")]
    public void ExistsInBothRoutineLanguagesKeepsParameterBinding(string language, string body)
    {
        string definition = $"CREATE FUNCTION lab.has_orders(p_min bigint) RETURNS SETOF bigint LANGUAGE {language} AS $$ {body} $$";
        var routine = new DatabaseRoutine(1, "lab", "has_orders", "f", "p_min bigint");
        var plan = new RoutineOptimizationPlanner().Prepare(new(routine, definition));
        Assert.True(plan.CanTest, string.Join(" ", plan.Notices) + plan.TestBlockReason);
        Assert.Contains("p_min", plan.ReplacementDefinition);
        Assert.DoesNotContain("ORDER BY", plan.ReplacementDefinition);
        Assert.DoesNotContain("LIMIT", plan.ReplacementDefinition);
        Assert.DoesNotContain("$1", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Theory]
    [InlineData(CoalesceFilterRewriteRule.Id, "SELECT o.id FROM lab.orders o WHERE COALESCE(o.customer_id,0)>1 AND o.id>p_min")]
    [InlineData(MergeInRewriteRule.Id, "SELECT o.id FROM lab.orders o WHERE o.customer_id IN(1,2) AND o.customer_id IN(2,3) AND o.id>p_min")]
    [InlineData(LeftJoinInnerRewriteRule.Id, "SELECT c.id FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id WHERE o.id>0 AND c.id>p_min")]
    public void MetadataRewritesInPlpgsqlKeepBindingsAndRequireFreshMetadata(string id, string sql)
    {
        string definition = $"CREATE FUNCTION lab.filtered(p_min bigint) RETURNS SETOF bigint LANGUAGE plpgsql AS $$ BEGIN RETURN QUERY {sql}; END; $$";
        var routine = new DatabaseRoutine(1, "lab", "filtered", "f", "p_min bigint");
        var engine = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(AggregationAndStructureRewriteTests.Tables()));
        var plan = new RoutineOptimizationPlanner(engine).Prepare(new(routine, definition));
        Assert.True(plan.CanTest, string.Join(" ", plan.Notices) + plan.TestBlockReason);
        var change = Assert.Single(plan.Changes);
        Assert.True(change.Suggestion.RuleId == id || change.Suggestion.AppliedSteps.Any(s => s.RuleId == id));
        Assert.True(plan.Update.RequiresRelationalMetadata);
        Assert.Contains("p_min", plan.ReplacementDefinition);
        Assert.DoesNotContain("$1", plan.ReplacementDefinition);
    }

    [Fact]
    public void CountColumnInRoutineKeepsParametersAndCanBeReplayed()
    {
        const string definition = "CREATE FUNCTION lab.has_orders(p_min bigint) RETURNS SETOF bigint LANGUAGE sql AS $$ SELECT c.id FROM lab.customers c WHERE (SELECT count(o.customer_id) FROM lab.orders o WHERE o.customer_id=c.id AND o.id>p_min)>0 $$";
        var routine = new DatabaseRoutine(1, "lab", "has_orders", "f", "p_min bigint");
        var plan = new RoutineOptimizationPlanner().Prepare(new(routine, definition));
        Assert.True(plan.CanTest, string.Join(" ", plan.Notices) + plan.TestBlockReason);
        Assert.Contains("IS DISTINCT FROM NULL", plan.ReplacementDefinition);
        Assert.Contains("p_min", plan.ReplacementDefinition);
        Assert.DoesNotContain("$1", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }
}
