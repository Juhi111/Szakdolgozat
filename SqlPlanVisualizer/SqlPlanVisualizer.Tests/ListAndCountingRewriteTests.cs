using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class ListAndCountingRewriteTests
{
    private static void None(string id, string sql) => Assert.DoesNotContain(new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(AggregationAndStructureRewriteTests.Tables())).Suggest(sql), s => s.RuleId == id);
    private static List<SqlAnalysisFinding> Findings(string sql, string id)
    {
        var parsed = new PostgreSqlQueryService().ParseSummary(sql);
        Assert.True(parsed.IsSuccess, parsed.ErrorMessage);
        return parsed.Statements.SelectMany(s => new SemanticSafetyRule().Analyze(s)).Where(f => f.RuleId == id).ToList();
    }

    [Theory]
    [InlineData("id<>1 AND id<>2", "id NOT IN (1, 2)")]
    [InlineData("1<>id AND 2<>id", "id NOT IN (1, 2)")]
    [InlineData("id!=1 AND id!=2 AND id!=3", "id NOT IN (1, 2, 3)")]
    [InlineData("name<>'a' AND name<>'b'", "name NOT IN ('a', 'b')")]
    [InlineData("NOT(id<>1 AND id<>2)", "NOT IN")]
    public void ExclusionsBecomeNotInAndPreserveUnknown(string predicate, string expected)
        => Assert.Contains(expected, AggregationAndStructureRewriteTests.One(AndToNotInRewriteRule.Id, "SELECT id FROM lab.orders WHERE " + predicate).SuggestedSql);
    [Fact]
    public void ExclusionsKeepOtherAndBranchesAndCanSimplifyBothColumns()
    {
        const string sql = "SELECT id FROM lab.orders WHERE id<>1 AND id<>2 AND customer_id<>3 AND customer_id<>4 AND id>0";
        var r = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).SuggestCombined(sql)!;
        Assert.Contains("id NOT IN (1, 2)", r.SuggestedSql);
        Assert.Contains("customer_id NOT IN (3, 4)", r.SuggestedSql);
        Assert.Contains("id > 0", r.SuggestedSql);
    }

    [Theory]
    [InlineData("id<>1 OR id<>2")]
    [InlineData("id<>1 AND customer_id<>2")]
    [InlineData("id<>1 AND id<>NULL")]
    [InlineData("id<>1 AND id<>'2'")]
    [InlineData("id<>1 AND id<>$1")]
    [InlineData("id<>1 AND id<>random()")]
    [InlineData("id<>1 AND id::int<>2")]
    [InlineData("id OPERATOR(custom.<>) 1 AND id<>2")]
    public void ExclusionsDeclineUnsupportedComparisons(string predicate) => None(AndToNotInRewriteRule.Id, "SELECT id FROM lab.orders WHERE " + predicate);

    [Theory]
    [InlineData("customer_id IN (1,2) OR customer_id IN (2,3)")]
    [InlineData("id>0 AND (customer_id IN (1,2) OR customer_id IN (2,3))")]
    [InlineData("customer_id IN (1,2) OR id=42 OR customer_id IN (2,3)")]
    [InlineData("customer_id IN (1,2) OR customer_id IN (2,3) OR customer_id IN (1,3)")]
    public void OrListsUnionWithoutLosingOtherBranches(string predicate)
    {
        var r = AggregationAndStructureRewriteTests.One(MergeInRewriteRule.Id, "SELECT id FROM lab.orders WHERE " + predicate);
        Assert.Contains("customer_id IN (1, 2, 3)", r.SuggestedSql);
        if (predicate.Contains("id=42")) Assert.Contains("id = 42", r.SuggestedSql);
        if (predicate.Contains("id>0")) Assert.Contains("id > 0", r.SuggestedSql);
    }
    [Theory]
    [InlineData("NOT(customer_id IN (1,2) OR customer_id IN (2,3))")]
    [InlineData("customer_id IN (1,NULL) OR customer_id IN (2,3)")]
    [InlineData("customer_id IN (1,$1) OR customer_id IN (2,3)")]
    [InlineData("customer_id IN (1,2) OR id IN (2,3)")]
    [InlineData("customer_id NOT IN (1,2) OR customer_id IN (2,3)")]
    [InlineData("name IN ('a','b') OR name IN ('b','c')")]
    public void OrUnionDoesNotBroadenUnsupportedScopes(string predicate) => None(MergeInRewriteRule.Id, "SELECT id FROM lab.orders WHERE " + predicate);
    [Fact]
    public void OrUnionKeepsMetadataContractAndCombinesToFixedPoint()
    {
        const string sql = "SELECT id FROM lab.orders WHERE customer_id IN (1,2) OR customer_id IN (2,3)";
        Assert.Empty(new MergeInRewriteRule(null).Suggest(sql));
        var engine = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(AggregationAndStructureRewriteTests.Tables()));
        var r = engine.SuggestCombined(sql)!;
        Assert.True(r.RequiresRelationalMetadata || r.AppliedSteps.Any(s => s.RequiresRelationalMetadata));
        Assert.DoesNotContain(engine.Suggest(r.SuggestedSql), s => s.RuleId == MergeInRewriteRule.Id);
    }

    [Theory]
    [InlineData("SELECT count(1) FROM lab.orders")]
    [InlineData("SELECT pg_catalog.count(42) FROM lab.orders")]
    [InlineData("SELECT count(-1) FILTER(WHERE id>1) FROM lab.orders")]
    [InlineData("SELECT count(0) OVER(ORDER BY id ROWS BETWEEN 1 PRECEDING AND CURRENT ROW) FROM lab.orders")]
    public void CountConstantKeepsAggregateContext(string sql)
    {
        var r = AggregationAndStructureRewriteTests.One(CountConstantRewriteRule.Id, sql);
        var a = Assert.Single(Parser.Parse(sql).Value!.Descendants<FuncCall>());
        var b = Assert.Single(Parser.Parse(r.SuggestedSql).Value!.Descendants<FuncCall>());
        Assert.True(b.AggStar); Assert.Empty(b.Args);
        Assert.Equal(a.AggFilter?.Deparse().GetValueOrThrow(), b.AggFilter?.Deparse().GetValueOrThrow());
        a.Args.Clear(); a.AggStar = true;
        Assert.Equal(a.Deparse().GetValueOrThrow(), b.Deparse().GetValueOrThrow());
    }
    [Theory]
    [InlineData("count(NULL)")]
    [InlineData("count(DISTINCT 1)")]
    [InlineData("count(id)")]
    [InlineData("count($1)")]
    [InlineData("count(1::int)")]
    [InlineData("count(1 ORDER BY id)")]
    [InlineData("custom.count(1)")]
    public void CountDeclinesNullDistinctAndExpressions(string expression) => None(CountConstantRewriteRule.Id, "SELECT " + expression + " FROM lab.orders");
    [Fact]
    public void RepeatedOrderKeepsFirstDirectionNullOrderAndOtherKeys()
    {
        var r = AggregationAndStructureRewriteTests.One(DuplicateOrderByRewriteRule.Id, "SELECT o.id,o.name FROM lab.orders o ORDER BY o.id DESC NULLS LAST,o.name,o.id ASC NULLS FIRST");
        Assert.EndsWith("ORDER BY o.id DESC NULLS LAST, o.name", r.SuggestedSql);
    }
    [Theory]
    [InlineData("ORDER BY 1,1")]
    [InlineData("ORDER BY lower(name),lower(name)")]
    [InlineData("ORDER BY name COLLATE \"C\",name COLLATE \"C\"")]
    [InlineData("ORDER BY id USING >,id USING >")]
    [InlineData("ORDER BY id,o.id")]
    public void OrderKeepsExpressionsCustomComparisonsAndUnprovenAliases(string order) => None(DuplicateOrderByRewriteRule.Id, "SELECT o.id,o.name FROM lab.orders o " + order);

    [Theory]
    [InlineData("count(*)", "", 1)]
    [InlineData("count(1)", "", 1)]
    [InlineData("count(o.id)", "", 0)]
    [InlineData("count(*) FILTER(WHERE o.id IS NOT NULL)", "", 0)]
    [InlineData("count(*)", "WHERE o.id>0", 0)]
    public void LeftJoinCountOnlyWarnsInSupportedContext(string aggregate, string where, int expected)
    {
        var sql = $"SELECT c.id,{aggregate} FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id {where} GROUP BY c.id";
        Assert.Equal(expected, Findings(sql, "COUNT_AFTER_LEFT_JOIN").Count);
    }
    [Theory]
    [InlineData("SELECT c.id,count(*) FROM lab.customers c JOIN lab.orders o ON c.id=o.customer_id GROUP BY c.id")]
    [InlineData("SELECT count(*) FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id")]
    [InlineData("SELECT c.id,(SELECT count(*) FROM lab.orders) FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id GROUP BY c.id")]
    [InlineData("SELECT o.id,count(*) FROM lab.customers c LEFT JOIN lab.orders o ON c.id=o.customer_id GROUP BY o.id")]
    public void LeftJoinCountDoesNotConfuseOtherScopes(string sql) => Assert.Empty(Findings(sql, "COUNT_AFTER_LEFT_JOIN"));

    [Theory]
    [InlineData("3/10*100", 1)]
    [InlineData("(-3)/10", 1)]
    [InlineData("(3/10)::numeric", 1)]
    [InlineData("amount/total", 1)]
    [InlineData("$1::int / $2::bigint", 1)]
    [InlineData("3::numeric/10", 0)]
    [InlineData("3.0/10", 0)]
    [InlineData("amount/10.0", 0)]
    [InlineData("f()/10", 0)]
    [InlineData("3/0", 0)]
    [InlineData("3 OPERATOR(custom./) 10", 0)]
    public void DivisionDistinguishesSyntaxFromUnknownTypes(string expression, int expected) => Assert.Equal(expected, Findings("SELECT " + expression + " FROM t", "INTEGER_DIVISION").Count);
    [Fact]
    public void UnknownDivisionIsConditionalAndSourcesAreLinked()
    {
        var f = Assert.Single(Findings("SELECT 1; SELECT amount/total FROM t", "INTEGER_DIVISION"));
        Assert.Contains("Ha mindkét", f.Description); Assert.Equal(2, f.StatementIndex); Assert.True(f.SourceOffset > 10);
        Assert.NotNull(RuleCatalog.Find(f.RuleId)); Assert.NotEmpty(f.Brief);
        Assert.Contains("Mindkét operandus egész", Assert.Single(Findings("SELECT 3/10", "INTEGER_DIVISION")).Description);
    }
    [Theory]
    [InlineData("int8", "mindkét operandus egész")]
    [InlineData("numeric", "nincs két egész")]
    [InlineData("float8", "nincs két egész")]
    public void DivisionMetadataConfirmsOrDisprovesIntegerTruncation(string type, string expected)
    {
        const string sql = "SELECT o.id/o.customer_id FROM lab.orders o";
        var result = new CombinedAnalysisResult(RelationalRewriteTests.Original(sql).Pair, Findings(sql, "INTEGER_DIVISION"), []);
        var observations = SqlFindingMetadataEvaluator.Evaluate(RelationalRewriteTests.Table("orders", type: type), result);
        var observation = Assert.Single(observations);
        Assert.Equal("INTEGER_DIVISION", observation.RelatedSqlRuleId);
        Assert.Contains(expected, observation.Description);
        Assert.Empty(SqlFindingMetadataEvaluator.Evaluate(RelationalRewriteTests.Table("customers"), result));
    }
    [Fact]
    public void DivisionMetadataDoesNotBorrowOuterTypesOrUnresolvedSchema()
    {
        foreach (var sql in new[] { "SELECT id/customer_id FROM orders", "SELECT (SELECT o.id/o.customer_id FROM lab.orders o) FROM lab.customers c" })
        {
            var result = new CombinedAnalysisResult(RelationalRewriteTests.Original(sql).Pair, Findings(sql, "INTEGER_DIVISION"), []);
            Assert.Empty(SqlFindingMetadataEvaluator.Evaluate(RelationalRewriteTests.Table("orders"), result));
        }
    }
    [Theory]
    [InlineData("SELECT count(1) FROM lab.orders o WHERE o.id>p_min")]
    [InlineData("SELECT o.id FROM lab.orders o WHERE o.id>p_min AND (o.customer_id<>1 AND o.customer_id<>2)")]
    [InlineData("SELECT o.id FROM lab.orders o WHERE o.id>p_min ORDER BY o.id,o.id")]
    public void StructuralRulesRestoreRoutineBindings(string sql)
    {
        var routine = new DatabaseRoutine(1, "lab", "filtered", "f", "p_min bigint");
        var definition = $"CREATE FUNCTION lab.filtered(p_min bigint) RETURNS SETOF bigint LANGUAGE plpgsql AS $$ BEGIN RETURN QUERY {sql}; END; $$";
        var plan = new RoutineOptimizationPlanner().Prepare(new(routine, definition));
        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));
        Assert.Contains("p_min", plan.ReplacementDefinition); Assert.DoesNotContain("$1", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }
}
