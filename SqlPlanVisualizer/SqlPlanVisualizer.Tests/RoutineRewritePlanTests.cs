using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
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

    [Theory]
    [InlineData("spv_demo_yearly_summary", 5)]
    [InlineData("spv_demo_daily_orders", 2)]
    [InlineData("spv_demo_monthly_orders", 3)]
    [InlineData("spv_demo_customer_orders", 2)]
    public void DemoUpdateStepsStayReplayableAfterBooleanExpressionRoundTrips(string name, int count)
    {
        string script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "szakdoga-lab-routines.sql"));
        var parsed = Parser.Parse(script).Value!;
        var raw = parsed.Stmts.Single(s => s.Stmt.CreateFunctionStmt?.Funcname.Last().String.Sval == name);
        var tree = new ParseResult { Version = parsed.Version };
        tree.Stmts.Add(raw.Clone());
        string[] values = name == "spv_demo_daily_orders" ? ["'2024-06-15'"] : name == "spv_demo_customer_orders" ? ["42"] : [];
        var plan = RoutineRewritePlan.Create(new(1, "szakdoga_lab", name, "f", ""), Parser.Deparse(tree).Value!, values)!;
        Assert.Equal(count, plan.Suggestion.AppliedSteps.Count);
        string current = plan.Suggestion.OriginalSql;
        foreach (var step in plan.Suggestion.AppliedSteps)
        {
            Assert.Equal(current, step.OriginalSql);
            Assert.Contains(SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting.SqlRewriteRuleFactory.CreateDefault().SelectMany(r => r.Suggest(current)),
                candidate => candidate.RuleId == step.RuleId && candidate.SuggestedSql == step.SuggestedSql);
            current = step.SuggestedSql;
        }
        Assert.Equal(current, plan.Suggestion.SuggestedSql);
        RoutineRewritePlan.Validate(plan.Update);
    }

    [Fact]
    public void ReplacementPreservesParametersDefaultsAndAttributesWithoutRestoringConstantsByText()
    {
        var plan = RoutineRewritePlan.Create(Routine, Definition, ["42"])!;
        Assert.Contains("42::int", plan.Suggestion.OriginalSql);
        Assert.Contains("IN (42, 7)", plan.Suggestion.SuggestedSql);
        Assert.Contains("o.customer_id = p_id", plan.Update.ReplacementDefinition);
        Assert.DoesNotContain("42::int", plan.Update.ReplacementDefinition);
        Assert.Contains("IN (42, 7)", plan.Update.ReplacementDefinition);
        Assert.StartsWith("CREATE OR REPLACE FUNCTION lab.demo", plan.Update.ReplacementDefinition);
        var function = Parser.Parse(plan.Update.ReplacementDefinition).Value!.Stmts[0].Stmt.CreateFunctionStmt;
        Assert.Equal(42, function.Parameters[0].FunctionParameter.Defexpr.AConst.Ival.Ival);
        Assert.Equal(Parser.Parse(Definition).Value!.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(o => o.DefElem.Defname == "cost").DefElem.Arg,
            function.Options.Single(o => o.DefElem.Defname == "cost").DefElem.Arg);
        Assert.Contains(function.Options, o => o.DefElem.Defname == "strict");
        Assert.Contains(function.Options, o => o.DefElem.Defname == "parallel");
        RoutineRewritePlan.Validate(plan.Update);
        var second = RoutineRewritePlan.Create(Routine, Definition, ["7"])!;
        Assert.Equal(plan.Update.ReplacementDefinition, second.Update.ReplacementDefinition);
        Assert.Contains("7::int", second.Suggestion.SuggestedSql);
    }

    [Fact]
    public void ValueSpecificDateOptimizationIsNotBakedIntoSavedRoutine()
    {
        const string definition = "CREATE FUNCTION lab.demo(p_day date) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.id FROM lab.orders o WHERE o.ordered_at::date = p_day AND o.status IN ('paid') $$";
        var plan = RoutineRewritePlan.Create(Routine, definition, ["'2024-06-15'"])!;
        Assert.Equal("SINGLETON_IN_REWRITE", plan.Suggestion.RuleId);
        Assert.Contains("o.ordered_at >= p_day::pg_catalog.date", plan.Update.ReplacementDefinition);
        Assert.Contains("o.ordered_at < (p_day::pg_catalog.date + 1)", plan.Update.ReplacementDefinition);
        Assert.Equal(plan.Update.ReplacementDefinition,
            RoutineRewritePlan.Create(Routine, definition, ["'2025-02-28'"])!.Update.ReplacementDefinition);
        Assert.DoesNotContain("2024-06-15", plan.Update.ReplacementDefinition);
        Assert.Contains("'2024-06-15'::date", plan.Suggestion.SuggestedSql);
    }

    [Fact]
    public void SqlProcedureGetsProcedureReplacementAndParameterizedTestSelect()
    {
        const string definition = "CREATE PROCEDURE lab.demo(p_id integer) LANGUAGE sql AS $$ SELECT o.id FROM lab.orders o WHERE o.id = p_id AND o.status IN ('paid') $$";
        var plan = RoutineRewritePlan.Create(Routine with { Kind = "p" }, definition, ["7"])!;
        Assert.StartsWith("CREATE OR REPLACE PROCEDURE", plan.Update.ReplacementDefinition);
        Assert.Contains("o.id = p_id", plan.Update.ReplacementDefinition);
        Assert.Contains("o.id = 7::int", plan.Suggestion.SuggestedSql);
        RoutineRewritePlan.Validate(plan.Update);
    }

    [Fact]
    public void TamperedDdlAndDifferentRoutineAreRejected()
    {
        var plan = RoutineRewritePlan.Create(Routine, Definition, ["42"])!;
        Assert.Throws<InvalidOperationException>(() => RoutineRewritePlan.Validate(plan.Update with { ReplacementDefinition = plan.Update.ReplacementDefinition + "; DROP TABLE lab.orders" }));
        Assert.Throws<InvalidOperationException>(() => RoutineRewritePlan.Validate(plan.Update with { Routine = Routine with { Name = "other" } }));
        Assert.Throws<InvalidOperationException>(() => RoutineRewritePlan.Validate(plan.Update with { ReplacementDefinition = plan.Update.ReplacementDefinition.Replace("p_id", "renamed") }));
    }

    [Fact]
    public void OnlyParameterIndependentRewritesCanProduceAnUpdate()
    {
        const string definition = "CREATE FUNCTION lab.demo(p_day date) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.id FROM lab.orders o WHERE o.ordered_at::date = p_day $$";
        Assert.Null(RoutineRewritePlan.Create(Routine, definition, ["'2024-06-15'"]));
    }
}
