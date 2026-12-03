using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineSqlPreparationTests
{
    private const string Definition = """
        CREATE FUNCTION public.demo(p_id integer, p_date date) RETURNS TABLE(id integer, label text)
        LANGUAGE sql AS $$ SELECT o.id, 'p_id' AS label FROM public.orders o
        WHERE o.id = p_id AND o.ordered_at >= p_date AND o.status = 'p_date' $$;
        """;

    [Fact]
    public void TypedParametersReplaceOnlyAstReferences()
    {
        var preparation = RoutineSqlPreparation.Parse(Definition);
        Assert.Equal(2, preparation.Parameters.Count);
        var sql = preparation.BuildSql(["42", "'2025-01-01'"]);
        Assert.Contains("42::int", sql);
        Assert.Contains("'2025-01-01'::date", sql);
        Assert.Contains("'p_id' AS label", sql);
        Assert.Contains("o.status = 'p_date'", sql);
        Assert.DoesNotContain("= p_id", sql);
        var second = preparation.BuildSql(["7", "'2024-01-01'"]);
        Assert.Contains("7::int", second);
        Assert.DoesNotContain("42", second);
    }

    [Theory]
    [InlineData("")]
    [InlineData("42; DELETE FROM public.orders")]
    [InlineData("(SELECT 42)")]
    [InlineData("random()")]
    [InlineData("42 LIMIT 1")]
    [InlineData("42::text")]
    public void ValuesMustBeSingleConstants(string value) => Assert.ThrowsAny<Exception>(() => RoutineSqlPreparation.Parse(Definition).BuildSql([value, "'2025-01-01'"]));

    [Theory]
    [InlineData("CREATE FUNCTION f() RETURNS integer LANGUAGE plpgsql AS $$ BEGIN RETURN 1; END $$")]
    [InlineData("CREATE PROCEDURE f(INOUT x integer) LANGUAGE sql AS $$ SELECT x $$")]
    [InlineData("CREATE FUNCTION f() RETURNS integer LANGUAGE sql AS $$ SELECT 1; SELECT 2 $$")]
    [InlineData("CREATE FUNCTION f() RETURNS integer LANGUAGE sql SECURITY DEFINER AS $$ SELECT 1 $$")]
    [InlineData("CREATE FUNCTION f() RETURNS integer LANGUAGE sql SET search_path = public AS $$ SELECT 1 $$")]
    [InlineData("CREATE FUNCTION f() RETURNS integer LANGUAGE sql AS $$ SELECT (SELECT 1) $$")]
    [InlineData("CREATE FUNCTION f() RETURNS integer LANGUAGE sql AS $$ DELETE FROM orders RETURNING id $$")]
    public void UnsupportedBodiesAreExplicitlyRejected(string definition) => Assert.ThrowsAny<Exception>(() => RoutineSqlPreparation.Parse(definition));

    [Fact]
    public void PositionalParametersAndEscapedTextArePreserved()
    {
        var preparation = RoutineSqlPreparation.Parse("CREATE FUNCTION f(text) RETURNS text LANGUAGE sql AS $$ SELECT $1 $$");
        Assert.Contains("'O''Brien'::text", preparation.BuildSql(["'O''Brien'"]));
        Assert.Contains("NULL::text", preparation.BuildSql(["NULL"]));
    }
}
