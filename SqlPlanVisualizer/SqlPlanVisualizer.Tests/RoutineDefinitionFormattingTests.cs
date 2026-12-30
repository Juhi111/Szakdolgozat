using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineDefinitionFormattingTests
{
    [Theory]
    [InlineData("p numeric(12, 2) DEFAULT round(12.345, 2)", false)]
    [InlineData("p numeric(12, 2) DEFAULT round(12.345, 2), q integer DEFAULT 1", true)]
    public void HeaderOnlySplitsCommasBetweenParameters(string parameters, bool multiline)
    {
        string definition = $"CREATE FUNCTION lab.demo({parameters}) RETURNS numeric LANGUAGE sql AS $$SELECT p$$";
        string formatted = NormalizeLines(SqlDisplayFormatter.FormatRoutineDefinition(definition));
        string header = formatted[..formatted.IndexOf("\nRETURNS", StringComparison.Ordinal)];
        Assert.Equal(multiline, header.Contains('\n'));
        AssertSqlRoutineEquivalent(definition, formatted);
        Assert.Equal(formatted, NormalizeLines(SqlDisplayFormatter.FormatRoutineDefinition(formatted)));
    }

    [Fact]
    public void NestedSelectKeepsBetweenBoundsAndJoinKeywordsTogether()
    {
        const string definition = """
            CREATE FUNCTION lab.demo() RETURNS TABLE(id integer, largest integer) LANGUAGE plpgsql AS $$
            BEGIN
                RETURN QUERY SELECT o.id, (SELECT max(i.id) FROM lab.orders i WHERE i.id BETWEEN 1 AND 9) FROM lab.orders o LEFT JOIN lab.customers c ON c.id = o.customer_id WHERE o.id BETWEEN 10 AND 20 AND c.active = true ORDER BY o.id;
            END;
            $$;
            """;
        string formatted = SqlDisplayFormatter.FormatRoutineDefinition(definition);
        string body = NormalizeLines(Body(Parse(formatted)));
        Assert.Contains("BETWEEN 1 AND 9", body);
        Assert.Contains("BETWEEN 10 AND 20", body);
        Assert.Contains("\n    LEFT JOIN lab.customers c", body);
        Assert.Contains("\n    ON c.id = o.customer_id", body);
        Assert.Contains("\n        AND c.active = true", body);
        AssertPlpgsqlEquivalent(definition, formatted);
        Assert.Equal(formatted, SqlDisplayFormatter.FormatRoutineDefinition(formatted));
    }

    [Fact]
    public void SqlRoutineFormatsHeaderAndBodyWithoutChangingEitherParsedMeaning()
    {
        const string definition = "CREATE OR REPLACE FUNCTION lab.daily_orders(p_day date) RETURNS TABLE(order_id integer, ordered_at timestamp, status text) LANGUAGE sql STABLE STRICT PARALLEL SAFE COST 17 ROWS 20 AS $$SELECT o.id, o.ordered_at, o.status FROM lab.orders o WHERE o.ordered_at >= p_day AND o.ordered_at < p_day + 1 AND o.status = 'paid' ORDER BY o.ordered_at, o.id$$";
        string formatted = SqlDisplayFormatter.FormatRoutineDefinition(definition);
        Assert.Contains("\nRETURNS TABLE (\n", NormalizeLines(formatted));
        Assert.Contains("\nLANGUAGE sql", NormalizeLines(formatted));
        Assert.Contains("\nSTABLE", NormalizeLines(formatted));
        Assert.Contains("\nSELECT o.id,", NormalizeLines(formatted));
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
    public void SqlRoutineKeepsCommentsInsideItsFormattedBody()
    {
        const string definition = "CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE sql AS $$-- fejléc 😀\nSELECT id FROM orders /* tábla */ WHERE id = 1; -- vége\n$$";
        string formatted = SqlDisplayFormatter.FormatRoutineDefinition(definition);
        Assert.NotEqual(definition, formatted);
        Assert.Contains("fejléc 😀", formatted);
        Assert.Contains("tábla", formatted);
        Assert.Contains("vége", formatted);
        AssertSqlRoutineEquivalent(definition, formatted);
        Assert.Equal(formatted, SqlDisplayFormatter.FormatRoutineDefinition(formatted));
    }

    [Theory]
    [InlineData("sql", "SELECT \"Név 😀\" || \"a\"\"b\"")]
    [InlineData("plpgsql", "BEGIN RETURN \"Név 😀\" || \"a\"\"b\"; END;")]
    public void GeneralFormatterRoutesQuotedRoutineParametersThroughTheHeaderFix(string language, string body)
    {
        string definition = $"CREATE FUNCTION lab.demo(\"Név 😀\" text, \"a\"\"b\" text) RETURNS text LANGUAGE {language} AS $body${body}$body$";
        string formatted = SqlDisplayFormatter.Format(definition);
        Assert.NotEqual(definition, formatted);
        Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(definition), formatted);
        var before = Parse(definition).Stmts.Single().Stmt.CreateFunctionStmt.Parameters;
        var after = Parse(formatted).Stmts.Single().Stmt.CreateFunctionStmt.Parameters;
        Assert.Equal(before.Count, after.Count);
        Assert.All(before.Zip(after), pair => Assert.True(pair.First.EqualsIgnoringLocations(pair.Second)));
    }

    [Fact]
    public void PlpgsqlBodyFormatsSelectButPreservesCommentsStringsAndProceduralCode()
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
        string originalBody = Body(Parse(definition));
        string displayedBody = Body(Parse(formatted));
        Assert.Equal(originalBody[..originalBody.IndexOf("RETURN QUERY", StringComparison.Ordinal)],
            displayedBody[..displayedBody.IndexOf("RETURN QUERY", StringComparison.Ordinal)]);
        Assert.Contains("\n    FROM lab.orders", NormalizeLines(displayedBody));
        AssertPlpgsqlEquivalent(definition, formatted);
        Assert.Equal(formatted, SqlDisplayFormatter.FormatRoutineDefinition(formatted));
    }

    [Fact]
    public void PlpgsqlSelectIntoFormatsLongReplacementWithoutLosingTargetsCommentsOrOrdering()
    {
        const string definition = """
            CREATE PROCEDURE lab.preview(p_from date, p_limit integer) LANGUAGE plpgsql AS $$
            DECLARE
                v_count bigint;
                v_total numeric;
            BEGIN
                IF p_from IS NULL THEN RAISE EXCEPTION 'Dátum szükséges'; END IF;
                SELECT count(*), coalesce(sum(o.amount), 0) INTO v_count, v_total FROM lab.orders o WHERE o.day >= p_from AND o.note <> 'FROM AND LIMIT' /* megőrzött */ AND o.id > 0;
                PERFORM o.id FROM lab.orders o WHERE o.day >= p_from ORDER BY o.id LIMIT p_limit;
            END;
            $$;
            """;
        string formatted = SqlDisplayFormatter.FormatRoutineDefinition(definition);
        string body = NormalizeLines(Body(Parse(formatted)));
        Assert.Contains("\n    FROM lab.orders", body);
        Assert.Contains("\n    WHERE o.day", body);
        Assert.Contains("\n        AND o.note", body);
        Assert.Contains("'FROM AND LIMIT' /* megőrzött */ AND", body);
        Assert.Contains("\n    ORDER BY o.id\n    LIMIT p_limit", body);
        AssertPlpgsqlEquivalent(definition, formatted);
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
    private static void AssertPlpgsqlEquivalent(string original, string formatted)
    {
        var source = Parse(original);
        var display = Parse(formatted);
        Assert.Equal(PlpgsqlNativeParser.Scan(Body(source)).Select(t => t.Text),
            PlpgsqlNativeParser.Scan(Body(display)).Select(t => t.Text));
        var before = PlpgsqlRoutineDocument.Parse(original);
        var after = PlpgsqlRoutineDocument.Parse(formatted);
        Assert.Equal(before.Selects.Select(s => Deparse(Parse(s.Sql))), after.Selects.Select(s => Deparse(Parse(s.Sql))));
        Assert.Equal(before.Selects.Select(s => IntoTokens(s.IntoClause)), after.Selects.Select(s => IntoTokens(s.IntoClause)));
        display.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval = Body(source);
        Assert.Equal(Deparse(source), Deparse(display));
    }
    private static string IntoTokens(string? sql) => sql is null ? "" : string.Join(" ", PlpgsqlNativeParser.Scan(sql).Select(t => t.Text));
    private static ParseResult Parse(string sql) => new PostgreSqlQueryParser().Parse(sql);
    private static string Body(ParseResult parsed) => parsed.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval;
    private static string Deparse(ParseResult parsed) => Parser.Deparse(parsed).Value!;
    private static string NormalizeLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);
}
