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
    public void PlpgsqlPredicateHighlightLeavesTheHeaderProceduralCodeAndQuerySuffixUnmarked()
    {
        string before = Routine("SELECT o.id FROM lab.orders o WHERE o.id IN (42) ORDER BY o.id LIMIT 10");
        string after = Routine("SELECT o.id FROM lab.orders o WHERE o.id = 42 ORDER BY o.id LIMIT 10");
        var display = RoutineDefinitionHighlight.Create(before, after);
        Assert.NotEmpty(display.Changes);
        string highlighted = string.Join(" ", display.Changes.Select(s => display.Text.Substring(s.Start, s.Length)));
        Assert.Contains("=", highlighted);
        Assert.DoesNotContain("CREATE", highlighted);
        Assert.DoesNotContain("IF p_day", highlighted);
        Assert.DoesNotContain("ORDER", highlighted);
        Assert.DoesNotContain("LIMIT", highlighted);
        Assert.True(display.Changes.Sum(s => s.Length) < display.Text.Length / 4);
        AssertSpans(display);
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
    public void RemovedDistinctMarksItsSurvivingSelectContext()
    {
        var display = RoutineDefinitionHighlight.Create(Routine("SELECT DISTINCT o.id FROM lab.orders o"), Routine("SELECT o.id FROM lab.orders o"));
        Assert.Contains(display.Changes, span => display.Text.Substring(span.Start, span.Length).Contains("SELECT", StringComparison.Ordinal));
        Assert.DoesNotContain("DISTINCT", display.Text);
        AssertSpans(display);
    }

    [Fact]
    public void LargeChangedExpressionUsesBoundedAlignmentAndKeepsTheWholeDefinition()
    {
        string before = Routine("SELECT ROW(" + string.Join(", ", Enumerable.Repeat("1", 800)) + ")");
        string after = Routine("SELECT ROW(" + string.Join(", ", Enumerable.Repeat("2", 800)) + ")");
        var display = RoutineDefinitionHighlight.Create(before, after);
        Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(after), display.Text);
        Assert.NotEmpty(display.Changes);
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
