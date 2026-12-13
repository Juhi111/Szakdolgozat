using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineDefinitionHighlightTests
{
    [Fact]
    public void FormattingAndUnquotedCaseChangesDoNotHighlightUnchangedSql()
    {
        string before = Routine("select o.id from lab.orders o where o.status = 'paid' order by o.id limit 10");
        string after = Routine("SELECT o.id\nFROM lab.orders o\nWHERE o.status = 'paid'\nORDER BY o.id LIMIT 10");
        var display = RoutineDefinitionHighlight.Create(before, after);
        Assert.Empty(display.Changes);
        Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(after), display.Text);
    }

    [Fact]
    public void PlpgsqlPredicateChangeHighlightsTheWholeSelectIncludingItsOrderingAndLimit()
    {
        string before = Routine("SELECT o.id FROM lab.orders o WHERE o.id IN (42) ORDER BY o.id LIMIT 10");
        string after = Routine("SELECT o.id FROM lab.orders o WHERE o.id = 42 ORDER BY o.id LIMIT 10");
        var display = RoutineDefinitionHighlight.Create(before, after);
        string highlighted = Highlighted(display).Single();
        Assert.StartsWith("SELECT o.id", highlighted);
        Assert.Contains("=", highlighted);
        Assert.DoesNotContain("CREATE", highlighted);
        Assert.DoesNotContain("IF p_day", highlighted);
        Assert.Contains("ORDER BY o.id", highlighted);
        Assert.EndsWith("LIMIT 10", highlighted);
        Assert.Equal(PlpgsqlRoutineDocument.Parse(display.Text).Selects.Single().OriginalText, highlighted);
        AssertSpans(display);
    }

    [Fact]
    public void MultiplePlpgsqlSelectsHighlightOnlyTheChangedStatementsAndPreserveIntoTargets()
    {
        const string original = """
            CREATE PROCEDURE lab.preview(p_id integer) LANGUAGE plpgsql AS $$
            DECLARE v_total bigint;
            BEGIN
                PERFORM o.id FROM lab.orders o WHERE o.active;
                SELECT count(*) INTO v_total FROM lab.orders o WHERE o.id IN (42);
                IF v_total > 0 THEN
                    RAISE NOTICE 'SELECT must stay unmarked';
                END IF;
                PERFORM o.id FROM lab.orders o WHERE o.id IN (p_id) ORDER BY o.id LIMIT 2;
            END;
            $$;
            """;
        string suggested = original.Replace("o.id IN (42)", "o.id = 42").Replace("o.id IN (p_id)", "o.id = p_id");
        var display = RoutineDefinitionHighlight.Create(original, suggested);
        string[] changed = Highlighted(display);
        Assert.Equal(2, changed.Length);
        var selects = PlpgsqlRoutineDocument.Parse(display.Text).Selects;
        Assert.Equal(selects.Skip(1).Select(select => select.OriginalText), changed);
        Assert.Contains("INTO v_total", changed[0]);
        Assert.StartsWith("PERFORM", changed[1]);
        Assert.EndsWith("LIMIT 2", changed[1]);
        Assert.DoesNotContain(changed, text => text.Contains("o.active") || text.Contains("RAISE"));
        AssertSpans(display);
    }

    [Fact]
    public void SqlRoutineHighlightsTheWholeChangedCteQueryButLeavesOtherSelectsUnmarked()
    {
        const string original = """
            CREATE FUNCTION lab.demo() RETURNS integer LANGUAGE sql AS $body$
                SELECT 7;
                WITH ids AS (SELECT o.id FROM lab.orders o WHERE o.id IN (42))
                SELECT id FROM ids ORDER BY id LIMIT 1;
            $body$;
            """;
        var display = RoutineDefinitionHighlight.Create(original, original.Replace("o.id IN (42)", "o.id = 42"));
        string changed = Highlighted(display).Single();
        Assert.StartsWith("WITH ids AS", changed);
        Assert.Contains("SELECT id", changed);
        Assert.EndsWith("LIMIT 1", changed);
        Assert.DoesNotContain("SELECT 7", changed);
        Assert.DoesNotContain("$body$", changed);
        Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(original.Replace("o.id IN (42)", "o.id = 42")), display.Text);
        AssertSpans(display);
    }

    [Fact]
    public void ProceduralChangesDoNotHighlightUnchangedSelects()
    {
        string original = Routine("SELECT 1");
        var display = RoutineDefinitionHighlight.Create(original, original.Replace("p_day IS NULL", "p_day IS NOT NULL"));
        Assert.Empty(display.Changes);
        Assert.Contains("p_day IS NOT NULL", display.Text);
    }

    [Theory]
    [InlineData("'MixedCase'", "'mixedcase'")]
    [InlineData("E'MixedCase'", "E'mixedcase'")]
    [InlineData("U&'MixedCase'", "U&'mixedcase'")]
    [InlineData("U&\"MixedCase\"", "U&\"mixedcase\"")]
    [InlineData("$str$MixedCase$str$", "$str$mixedcase$str$")]
    public void QuotedContentRetainsCaseWhenCompared(string before, string after)
    {
        var display = RoutineDefinitionHighlight.Create(Routine("SELECT " + before), Routine("SELECT " + after));
        Assert.Contains(display.Changes, span => display.Text.Substring(span.Start, span.Length).Contains("mixedcase", StringComparison.Ordinal));
        AssertSpans(display);
    }

    [Fact]
    public void RemovedDistinctHighlightsTheWholeRemainingSelect()
    {
        var display = RoutineDefinitionHighlight.Create(Routine("SELECT DISTINCT o.id FROM lab.orders o"), Routine("SELECT o.id FROM lab.orders o"));
        Assert.Equal(PlpgsqlRoutineDocument.Parse(display.Text).Selects.Single().OriginalText, Highlighted(display).Single());
        Assert.DoesNotContain("DISTINCT", display.Text);
        AssertSpans(display);
    }

    [Fact]
    public void LargeChangedExpressionHasOneHighlightAndKeepsTheWholeDefinition()
    {
        string before = Routine("SELECT ROW(" + string.Join(", ", Enumerable.Repeat("1", 800)) + ")");
        string after = Routine("SELECT ROW(" + string.Join(", ", Enumerable.Repeat("2", 800)) + ")");
        var display = RoutineDefinitionHighlight.Create(before, after);
        Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(after), display.Text);
        Assert.Single(display.Changes);
        AssertSpans(display);
    }

    [Fact]
    public void OversizedDefinitionRemainsCompleteWithoutExpensiveHighlighting()
    {
        string sql = new(' ', 150_001);
        sql += Routine("SELECT 1");
        var display = RoutineDefinitionHighlight.Create("", sql);
        Assert.Equal(sql, display.Text);
        Assert.Empty(display.Changes);
    }

    [Fact]
    public void ManyStatementsKeepTheCompleteDefinitionWithoutHighlighting()
    {
        string before = "CREATE FUNCTION lab.many() RETURNS integer LANGUAGE sql AS $$" + string.Concat(Enumerable.Repeat("SELECT 1;", 129)) + "$$;";
        string after = before.Replace("SELECT 1", "SELECT 2", StringComparison.Ordinal);
        var display = RoutineDefinitionHighlight.Create(before, after);
        Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(after), display.Text);
        Assert.Empty(display.Changes);
    }

    [Fact]
    public void NativeScannerKeepsUtf16OffsetsAndLineNumbersAcrossUnicodeAndComments()
    {
        const string sql = "-- árvíz 😀\r\nSELECT U&\"Név\", 'ő😀',\r\n/* sor\r\n második 😀 */ 'vége'\r\nFROM \"Táblázat😀\";";
        var tokens = PlpgsqlNativeParser.Scan(sql);
        Assert.Equal(["SELECT", "U&\"Név\"", ",", "'ő😀'", ",", "'vége'", "FROM", "\"Táblázat😀\"", ";"], tokens.Select(t => t.Text));
        Assert.Equal([2, 2, 2, 2, 2, 4, 5, 5, 5], tokens.Select(t => t.Line));
        foreach (var token in tokens)
        {
            Assert.Equal(token.Text, sql[token.Start..token.End]);
            Assert.Equal(1 + sql.AsSpan(0, token.Start).Count('\n'), token.Line);
        }
        Assert.Equal(sql.IndexOf("'vége'", StringComparison.Ordinal), tokens.Single(t => t.Text == "'vége'").Start);
    }

    [Fact]
    public void NativeScannerCountsNewlinesInsideMultilineLiterals()
    {
        const string sql = "SELECT $text$árvíz\r\n😀$text$, 'másik\nérték' FROM orders;";
        var tokens = PlpgsqlNativeParser.Scan(sql);
        var from = tokens.Single(t => t.Text == "FROM");
        Assert.Equal(3, from.Line);
        Assert.Equal(sql.IndexOf("FROM", StringComparison.Ordinal), from.Start);
        Assert.All(tokens, token => Assert.Equal(1 + sql.AsSpan(0, token.Start).Count('\n'), token.Line));
    }

    private static string Routine(string query) =>
        "CREATE FUNCTION lab.demo(p_day date) RETURNS SETOF integer LANGUAGE plpgsql AS $body$\nBEGIN\n    IF p_day IS NULL THEN RETURN; END IF;\n    RETURN QUERY " + query + ";\nEND;\n$body$;";

    private static string[] Highlighted(RoutineDefinitionDisplay display) =>
        display.Changes.Select(span => display.Text.Substring(span.Start, span.Length)).ToArray();

    private static void AssertSpans(RoutineDefinitionDisplay display)
    {
        int end = 0;
        foreach (var span in display.Changes)
        {
            Assert.InRange(span.Start, end, display.Text.Length - 1);
            Assert.InRange(span.Length, 1, display.Text.Length - span.Start);
            end = span.Start + span.Length;
        }
    }
}
