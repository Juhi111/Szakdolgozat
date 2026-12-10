using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineRewritePlanTests
{
    private const string Definition = """
        CREATE FUNCTION lab.demo(p_id integer DEFAULT 42) RETURNS SETOF integer
        LANGUAGE sql STABLE STRICT PARALLEL SAFE COST 17 ROWS 20 AS $body$
        SELECT o.id FROM lab.orders o WHERE o.customer_id = p_id AND o.id IN (42, 42, 7)
        $body$;
        """;
    private static DatabaseRoutine Routine => new(1, "lab", "demo", "f", "p_id integer");
    private static RoutineOptimizationPlan Prepare(string definition = Definition, DatabaseRoutine? routine = null)
        => new RoutineOptimizationPlanner().Prepare(new(routine ?? Routine, definition));

    [Theory]
    [InlineData("spv_demo_yearly_summary", 5)]
    [InlineData("spv_demo_daily_orders", 3)]
    [InlineData("spv_demo_monthly_orders", 3)]
    [InlineData("spv_demo_customer_orders", 2)]
    public void DemoUpdateStepsStayReplayableAfterBooleanExpressionRoundTrips(string name, int count)
    {
        string script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "szakdoga-lab-routines.sql"));
        var parsed = Parser.Parse(script).Value!;
        var raw = parsed.Stmts.Single(s => s.Stmt.CreateFunctionStmt?.Funcname.Last().String.Sval == name);
        var tree = new ParseResult { Version = parsed.Version };
        tree.Stmts.Add(raw.Clone());
        var plan = Prepare(Parser.Deparse(tree).Value!, new(1, "szakdoga_lab", name, "f", ""));
        Assert.True(plan.CanTest, plan.TestBlockReason);
        var suggestion = Assert.Single(plan.Changes).Suggestion;
        Assert.Equal(count, suggestion.AppliedSteps.Count);
        string current = suggestion.OriginalSql;
        foreach (var step in suggestion.AppliedSteps)
        {
            Assert.Equal(current, step.OriginalSql);
            Assert.Contains(SqlRewriteRuleFactory.CreateDefault().SelectMany(r => r.Suggest(current)),
                candidate => candidate.RuleId == step.RuleId && candidate.SuggestedSql == step.SuggestedSql);
            current = step.SuggestedSql;
        }
        Assert.Equal(current, suggestion.SuggestedSql);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void ReplacementPreservesParametersDefaultsAndAttributesWithoutRestoringConstantsByText()
    {
        var plan = Prepare();
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.Contains("42::int", RoutineTestSql.Bind(plan, ["42"]));
        Assert.Contains("IN (42, 7)", RoutineTestSql.Bind(plan, ["42"], suggested: true));
        Assert.Contains("o.customer_id = p_id", plan.ReplacementDefinition);
        Assert.DoesNotContain("42::int", plan.ReplacementDefinition);
        Assert.Contains("IN (42, 7)", plan.ReplacementDefinition);
        Assert.StartsWith("CREATE OR REPLACE FUNCTION lab.demo", plan.ReplacementDefinition);
        var function = Parser.Parse(plan.ReplacementDefinition).Value!.Stmts[0].Stmt.CreateFunctionStmt;
        Assert.Equal(42, function.Parameters[0].FunctionParameter.Defexpr.AConst.Ival.Ival);
        Assert.Equal(Parser.Parse(Definition).Value!.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(o => o.DefElem.Defname == "cost").DefElem.Arg,
            function.Options.Single(o => o.DefElem.Defname == "cost").DefElem.Arg);
        Assert.Contains(function.Options, o => o.DefElem.Defname == "strict");
        Assert.Contains(function.Options, o => o.DefElem.Defname == "parallel");
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
        string replacement = plan.ReplacementDefinition;
        Assert.Contains("7::int", RoutineTestSql.Bind(plan, ["7"], suggested: true));
        Assert.Equal(replacement, plan.ReplacementDefinition);
    }

    [Fact]
    public void ParameterizedDateRangeIsMeasuredWithoutBakingTestValuesIntoSavedRoutine()
    {
        const string definition = "CREATE FUNCTION lab.demo(p_day date) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.id FROM lab.orders o WHERE o.ordered_at::date = p_day AND o.status IN ('paid') $$";
        var plan = Prepare(definition);
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.Equal(new[] { "DATE_CAST_RANGE_REWRITE", "SINGLETON_IN_REWRITE" }, Assert.Single(plan.Changes).Suggestion.AppliedSteps.Select(s => s.RuleId).Order());
        Assert.Contains("o.ordered_at >= p_day::pg_catalog.date", plan.ReplacementDefinition);
        Assert.Contains("o.ordered_at < (p_day::pg_catalog.date + 1)", plan.ReplacementDefinition);
        Assert.DoesNotContain("2024-06-15", plan.ReplacementDefinition);
        Assert.Contains("'2024-06-15'::date", RoutineTestSql.Bind(plan, ["'2024-06-15'"], suggested: true));
        Assert.Contains("'2025-02-28'::date", RoutineTestSql.Bind(plan, ["'2025-02-28'"], suggested: true));
        Assert.Equal(plan.ReplacementDefinition, Prepare(definition).ReplacementDefinition);
    }

    [Fact]
    public void SqlProcedureGetsProcedureReplacementAndParameterizedTestSelect()
    {
        const string definition = "CREATE PROCEDURE lab.demo(p_id integer) LANGUAGE sql AS $$ SELECT o.id FROM lab.orders o WHERE o.id = p_id AND o.status IN ('paid') $$";
        var plan = Prepare(definition, Routine with { Kind = "p" });
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.StartsWith("CREATE OR REPLACE PROCEDURE", plan.ReplacementDefinition);
        Assert.Contains("o.id = p_id", plan.ReplacementDefinition);
        Assert.Contains("o.id = 7::int", RoutineTestSql.Bind(plan, ["7"], suggested: true));
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void TamperedDdlAndDifferentRoutineAreRejected()
    {
        var plan = Prepare();
        Assert.Throws<InvalidOperationException>(() => RoutineOptimizationPlanner.ValidateUpdate(plan.Update with { ReplacementDefinition = plan.ReplacementDefinition + "; DROP TABLE lab.orders" }));
        Assert.Throws<InvalidOperationException>(() => RoutineOptimizationPlanner.ValidateUpdate(plan.Update with { Routine = Routine with { Name = "other" } }));
        Assert.Throws<InvalidOperationException>(() => RoutineOptimizationPlanner.ValidateUpdate(plan.Update with { ReplacementDefinition = plan.ReplacementDefinition.Replace("p_id", "renamed") }));
    }

    [Fact]
    public void ParameterizedDatePredicateAloneCanProduceAnUpdate()
    {
        const string definition = "CREATE FUNCTION lab.demo(p_day date) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.id FROM lab.orders o WHERE o.ordered_at::date = p_day $$";
        var plan = Prepare(definition);
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.Equal("DATE_CAST_RANGE_REWRITE", Assert.Single(plan.Changes).Suggestion.RuleId);
        Assert.Contains("p_day", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }
}
