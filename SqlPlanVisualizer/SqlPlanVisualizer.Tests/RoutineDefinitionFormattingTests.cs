using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineDefinitionFormattingTests
{
    [Fact]
    public void SqlRoutineFormatsHeaderAndBodyWithoutChangingEitherParsedMeaning()
    {
        const string definition = "CREATE OR REPLACE FUNCTION lab.daily_orders(p_day date) RETURNS TABLE(order_id integer, ordered_at timestamp, status text) LANGUAGE sql STABLE STRICT PARALLEL SAFE COST 17 ROWS 20 AS $$SELECT o.id, o.ordered_at, o.status FROM lab.orders o WHERE o.ordered_at >= p_day AND o.ordered_at < p_day + 1 AND o.status = 'paid' ORDER BY o.ordered_at, o.id$$";
        string formatted = SqlDisplayFormatter.FormatRoutineDefinition(definition);
        Assert.Contains("\nRETURNS TABLE (\n", NormalizeLines(formatted));
        Assert.Contains("\nLANGUAGE sql", NormalizeLines(formatted));
        Assert.Contains("\nSTABLE", NormalizeLines(formatted));
        Assert.Contains("\nSELECT o.id,\n", NormalizeLines(formatted));
        Assert.Contains("\nFROM lab.orders", NormalizeLines(formatted));
        Assert.Contains("\nWHERE", NormalizeLines(formatted));
        Assert.Contains("\n    AND", NormalizeLines(formatted));
        AssertSqlRoutineEquivalent(definition, formatted);
        Assert.Equal(formatted, SqlDisplayFormatter.FormatRoutineDefinition(formatted));
    }

    [Theory]
    [InlineData("CREATE FUNCTION lab.demo(p text DEFAULT 'ékezet') RETURNS text LANGUAGE sql AS 'SELECT p || '' it''''s fine'''")]
    [InlineData("CREATE PROCEDURE lab.demo(p integer, q integer DEFAULT 1) LANGUAGE sql AS $$ SELECT p, q; SELECT p + q $$")]
    [InlineData("CREATE FUNCTION lab.demo() RETURNS text LANGUAGE sql AS $body$ SELECT '$$', '$spv0$', $inner$WHERE AS$$$inner$ $body$")]
    public void SqlRoutineKeepsEscapedTextParametersAndMultipleStatements(string definition)
    {
        string formatted = SqlDisplayFormatter.FormatRoutineDefinition(definition);
        Assert.NotEqual(definition, formatted);
        AssertSqlRoutineEquivalent(definition, formatted);
        Assert.Equal(formatted, SqlDisplayFormatter.FormatRoutineDefinition(formatted));
    }

    [Fact]
    public void PlpgsqlBodyPreservesCommentsStringsAndProceduralCodeExactly()
    {
        const string definition = """
            CREATE OR REPLACE FUNCTION lab.demo(p_day date) RETURNS SETOF integer LANGUAGE plpgsql AS $body$
            DECLARE
                message text := 'SELECT WHERE $body_in_text$';
            BEGIN
                -- Ezt a megjegyzést és a helyi változót megtartjuk.
                IF p_day IS NULL THEN
                    RAISE NOTICE '%', message;
                    RETURN;
                END IF;
                RETURN QUERY SELECT o.id FROM lab.orders o WHERE o.ordered_at::date = p_day;
            END;
            $body$;
            """;
        string formatted = SqlDisplayFormatter.FormatRoutineDefinition(definition);
        Assert.Contains("\nLANGUAGE plpgsql", NormalizeLines(formatted));
        Assert.Equal(Body(Parse(definition)), Body(Parse(formatted)));
        Assert.Equal(Deparse(Parse(definition)), Deparse(Parse(formatted)));
        Assert.Equal(formatted, SqlDisplayFormatter.FormatRoutineDefinition(formatted));
    }

    [Theory]
    [InlineData("CREATE FUNCTION incomplete(")]
    [InlineData("SELECT 1")]
    [InlineData("CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE c AS 'library', 'symbol'")]
    [InlineData("CREATE FUNCTION lab.a() RETURNS integer LANGUAGE sql AS $$SELECT 1$$; CREATE FUNCTION lab.b() RETURNS integer LANGUAGE sql AS $$SELECT 2$$")]
    public void UnsupportedOrInvalidInputRemainsUnchanged(string definition) =>
        Assert.Equal(definition, SqlDisplayFormatter.FormatRoutineDefinition(definition));

    private static void AssertSqlRoutineEquivalent(string original, string formatted)
    {
        var source = Parse(original);
        var display = Parse(formatted);
        Assert.Equal(Deparse(Parse(Body(source))), Deparse(Parse(Body(display))));
        display.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval = Body(source);
        Assert.Equal(Deparse(source), Deparse(display));
    }
    private static ParseResult Parse(string sql) => new PostgreSqlQueryParser().Parse(sql);
    private static string Body(ParseResult parsed) => parsed.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval;
    private static string Deparse(ParseResult parsed) => Parser.Deparse(parsed).Value!;
    private static string NormalizeLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
