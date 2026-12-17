using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineSqlPreparationTests
{
    private const string Definition = """
        CREATE FUNCTION public.demo(p_id integer, p_date date) RETURNS TABLE(id integer, label text)
        LANGUAGE sql AS $$ SELECT o.id, 'p_id' AS label FROM public.orders o
        WHERE o.id = p_id AND o.ordered_at >= p_date AND o.status = 'p_date' AND o.id IN (1, 1, 2) $$;
        """;
    private static RoutineOptimizationPlan Prepare(string definition = Definition, string kind = "f")
        => new RoutineOptimizationPlanner().Prepare(new(new(1, "public", "demo", kind, ""), definition));

    [Theory]
    [InlineData("SELECT 'x'::text", "text", true)]
    [InlineData("SELECT 'x'::text", "p_value", false)]
    [InlineData("SELECT CASE WHEN true THEN 1 ELSE 2 END", "case", true)]
    [InlineData("SELECT coalesce(NULL, 1)", "coalesce", true)]
    [InlineData("SELECT (SELECT 1 AS answer)", "answer", true)]
    [InlineData("SELECT 1 AS first_name UNION SELECT 2 AS second_name", "first_name", true)]
    [InlineData("SELECT 1 AS first_name UNION SELECT 2 AS second_name", "second_name", false)]
    [InlineData("VALUES (1), (2)", "column1", true)]
    [InlineData("VALUES (1), (2)", "p_value", false)]
    [InlineData("SELECT * FROM orders", "p_value", true)]
    [InlineData("SELECT EXTRACT(year FROM created_at)", "date_part", true)]
    [InlineData("SELECT EXTRACT(year FROM created_at)::int", "date_part", true)]
    [InlineData("SELECT EXTRACT(year FROM created_at) AS extract", "date_part", false)]
    [InlineData("SELECT extract FROM orders", "extract", true)]
    [InlineData("SELECT extract FROM orders", "date_part", false)]
    public void DerivedColumnNamesProtectParameterBinding(string projection, string parameter, bool conflict)
    {
        string reason = RoutineSelectPreparation.ProjectionConflictReason($"SELECT 1 FROM ({projection}) q", [parameter]);
        Assert.Equal(conflict, reason.Length > 0);
    }

    [Fact]
    public void TypedParametersReplaceOnlyAstReferences()
    {
        var plan = Prepare();
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.Equal(2, plan.Parameters.Count);
        var sql = RoutineTestSql.Bind(plan, ["42", "'2025-01-01'"]);
        Assert.Contains("42::int", sql);
        Assert.Contains("'2025-01-01'::date", sql);
        Assert.Contains("'p_id' AS label", sql);
        Assert.Contains("o.status = 'p_date'", sql);
        Assert.DoesNotContain("= p_id", sql);
        var second = RoutineTestSql.Bind(plan, ["7", "'2024-01-01'"]);
        Assert.Contains("7::int", second);
        Assert.DoesNotContain("42", second);
    }

    [Theory]
    [InlineData("")]
    [InlineData("(SELECT 42)")]
    [InlineData("random()")]
    [InlineData("42 LIMIT 1")]
    [InlineData("42::text")]
    [InlineData("42 AS value")]
    [InlineData("42, 43")]
    [InlineData("42 FROM orders")]
    [InlineData("42 UNION SELECT 43")]
    [InlineData("42\0")]
    public void ValuesMustBeSingleConstants(string value)
        => Assert.ThrowsAny<Exception>(() => RoutineTestSql.Bind(Prepare(), [value, "'2025-01-01'"]));

    [Fact]
    public async Task MultipleStatementsAreRejectedBeforeOpeningTheDatabaseConnection()
    {
        var service = new RoutineOptimizationService();
        await Assert.ThrowsAsync<FormatException>(() => service.TestAsync(Prepare(),
            [new("Invalid input", ["42; DELETE FROM public.orders", "'2025-01-01'"])], 5,
            new() { Host = "unavailable.invalid", Database = "unused", Username = "unused" }, ""));
    }

    [Fact]
    public void InvalidUnicodeValueIsRejectedBeforeCallingTheNativeParser()
        => Assert.Throws<FormatException>(() => RoutineTestSql.Bind(Prepare(), ["42", "'" + (char)0xd800 + "'"]));

    [Theory]
    [InlineData("integer", true)]
    [InlineData("pg_catalog.int4", true)]
    [InlineData("numeric(12,2)", true)]
    [InlineData("timestamp with time zone", true)]
    [InlineData("integer[]", false)]
    [InlineData("public.integer", false)]
    [InlineData("integer AS value", false)]
    [InlineData("integer; SELECT 1", false)]
    [InlineData("integer FROM orders", false)]
    public void ParameterTypeParsingAcceptsOnlySupportedTypes(string sqlType, bool expected)
        => Assert.Equal(expected, RoutineSelectPreparation.TryReadType(sqlType, out _));

    [Theory]
    [InlineData("CREATE FUNCTION public.demo() RETURNS integer LANGUAGE sql SECURITY DEFINER AS $$ SELECT 1 WHERE 1 IN (1) $$")]
    [InlineData("CREATE FUNCTION public.demo() RETURNS integer LANGUAGE sql SET search_path = public AS $$ SELECT 1 WHERE 1 IN (1) $$")]
    [InlineData("CREATE FUNCTION public.demo() RETURNS integer LANGUAGE sql AS $$ DELETE FROM orders RETURNING id $$")]
    public void UnsupportedBodiesHaveNoMeasurableChanges(string definition)
    {
        var plan = Prepare(definition);
        Assert.False(plan.CanTest);
        Assert.False(plan.HasChanges);
        Assert.NotEmpty(plan.Notices);
    }

    [Theory]
    [InlineData("CREATE FUNCTION public.demo(p_id integer) RETURNS SETOF integer LANGUAGE plpgsql AS $$ BEGIN RETURN QUERY SELECT o.id FROM public.orders o WHERE o.id = p_id AND o.id IN (1, 1); END $$", 1)]
    [InlineData("CREATE FUNCTION public.demo(p_id integer) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.id FROM public.orders o WHERE o.id = p_id AND o.id IN (1, 1); SELECT o.id FROM public.orders o WHERE o.id = p_id AND o.id IN (2, 2) $$", 2)]
    [InlineData("CREATE FUNCTION public.demo(p_id integer) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.id FROM public.orders o WHERE o.id = p_id AND o.id IN (1, 1) AND EXISTS (SELECT 1 FROM public.items i WHERE i.id = o.id) $$", 1)]
    public void CurrentPipelineSupportsPlpgsqlMultipleSelectsAndNestedQueries(string definition, int count)
    {
        var plan = Prepare(definition);
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.Equal(count, plan.Changes.Count);
        var values = RoutineSelectPreparation.ReadValues(plan.Parameters, ["42"]);
        foreach (var change in plan.Changes)
            Assert.Contains("42::int", RoutineSelectPreparation.Bind(change.Suggestion.OriginalSql, change.InputBindings, values));
    }

    [Fact]
    public void MutableInoutValuesAreNotPretendedToBeIndependentInputs()
    {
        var plan = Prepare("CREATE PROCEDURE public.demo(INOUT p_id integer) LANGUAGE sql AS $$ SELECT o.id FROM public.orders o WHERE o.id = p_id AND o.id IN (1, 1) $$", "p");
        Assert.True(plan.HasChanges);
        Assert.False(plan.CanTest);
        Assert.Contains("módosítható paraméter", plan.TestBlockReason);
    }

    [Fact]
    public void PositionalParametersAndEscapedTextArePreserved()
    {
        var plan = Prepare("CREATE FUNCTION public.demo(text) RETURNS text LANGUAGE sql AS $$ SELECT $1 FROM public.orders o WHERE o.id IN (1,1) $$");
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.Contains("'O''Brien'::text", RoutineTestSql.Bind(plan, ["'O''Brien'"]));
        Assert.Contains("NULL::text", RoutineTestSql.Bind(plan, ["NULL"]));
    }
}

internal static class RoutineTestSql
{
    internal static string Bind(RoutineOptimizationPlan plan, IReadOnlyList<string> values, bool suggested = false)
    {
        var change = Assert.Single(plan.Changes);
        return RoutineSelectPreparation.Bind(suggested ? change.Suggestion.SuggestedSql : change.Suggestion.OriginalSql,
            change.InputBindings, RoutineSelectPreparation.ReadValues(plan.Parameters, values));
    }
}
