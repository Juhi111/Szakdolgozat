using PgSqlParser.Utils;
using System.Text;
using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests.ParserTests;

public sealed class PostgreSqlUnicodeTests
{
    [Fact]
    public void ScannerReturnsCharacterOffsetsAndLinesAfterUnicodeAndMultilineTokens()
    {
        const string sql = "-- ő😀\n/* első\nmásodik */ SELECT 'ű\nő', \"Ő\";\nSELECT 2";
        var tokens = PlpgsqlNativeParser.Scan(sql);
        Assert.DoesNotContain(tokens, token => token.Text.StartsWith("--") || token.Text.StartsWith("/*"));
        Assert.All(tokens, token =>
        {
            Assert.Equal(token.Text, sql[token.Start..token.End]);
            Assert.Equal(1 + sql.AsSpan(0, token.Start).Count('\n'), token.Line);
        });
        Assert.Equal(new[] { 3, 5 }, tokens.Where(token => token.Text == "SELECT").Select(token => token.Line));
        var name = Assert.Single(tokens.Where(token => token.Text == "\"Ő\""));
        Assert.Equal(sql.IndexOf("\"Ő\"", StringComparison.Ordinal), name.Start);
    }

    private const string UnionSql = """
        -- Két időszak UNION ALL-lal
        -- Vizsgálandó részek: Mindkét ágban dátumtartomány, aritmetika és IN-egyszerűsítés, az UNION ALL megmarad.
        SELECT o.id, o.customer_id, o.amount, 'január' AS period
        FROM spv_playground.orders AS o
        WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-01-01'
          AND o.amount + 10 > 90 AND o.status IN ('paid', 'paid')
        UNION ALL
        SELECT o.id, o.customer_id, o.amount, 'február' AS period
        FROM spv_playground.orders AS o
        WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-02-01';
        """;

    [Fact]
    public void HungarianUnionExamplePreservesBothLiteralsAndNativeByteLocations()
    {
        var parsed = new PostgreSqlQueryParser().Parse(UnionSql);
        var select = Assert.Single(parsed.Stmts).Stmt.SelectStmt;
        Assert.Equal(SetOperation.SetopUnion, select.Op); Assert.True(select.All);
        var january = select.Larg.TargetList[3].ResTarget.Val.AConst;
        var february = select.Rarg.TargetList[3].ResTarget.Val.AConst;
        Assert.Equal("január", january.Sval.Sval); Assert.Equal("február", february.Sval.Sval);
        Assert.Equal(Encoding.UTF8.GetByteCount(UnionSql.AsSpan(0, UnionSql.IndexOf("'január'", StringComparison.Ordinal))), january.Location);
        Assert.Equal(Encoding.UTF8.GetByteCount(UnionSql.AsSpan(0, UnionSql.IndexOf("'február'", StringComparison.Ordinal))), february.Location);
        Assert.NotEqual(UnionSql.IndexOf("'január'", StringComparison.Ordinal), january.Location);
    }

    [Theory]
    [InlineData("árvíztűrő tükörfúrógép")]
    [InlineData("東京–Ελληνικά–العربية")]
    [InlineData("árvíz🙂𐐷")]
    [InlineData("e\u0301 ≠ é")]
    public void UnicodeLiteralsAndIdentifiersRoundTripWithoutReplacement(string value)
    {
        string sql = $"SELECT '{value}' AS \"{value}\";";
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        var target = Assert.Single(parsed.Stmts).Stmt.SelectStmt.TargetList[0].ResTarget;
        Assert.Equal(value, target.Name); Assert.Equal(value, target.Val.AConst.Sval.Sval);
        var output = Parser.Deparse(parsed);
        Assert.Null(output.Error); Assert.NotNull(output.Value);
        var roundTrip = new PostgreSqlQueryParser().Parse(output.Value!);
        var actual = roundTrip.Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget;
        Assert.Equal(value, actual.Name); Assert.Equal(value, actual.Val.AConst.Sval.Sval);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StatementRangesAreUtf16AndSelectOnlyTheRequestedUnicodeStatement(bool finalSemicolon)
    {
        const string first = "-- Árvíz🙂\nSELECT 'első🌍' AS \"érték\"";
        const string second = "\n-- Második őű𐐷\nSELECT id, 'február🙂' AS period FROM orders WHERE status IN ('fizetett', 'fizetett')";
        const string third = "\nSELECT 'harmadik'";
        string sql = first + ";" + second + ";" + third + (finalSemicolon ? ";" : "");
        var summary = new PostgreSqlQueryService().ParseSummary(sql);
        Assert.True(summary.IsSuccess, summary.ErrorMessage); Assert.Equal(3, summary.Statements.Count);
        // A 2.x utasítástartomány az első SQL-tokenen kezdődik, a bevezető komment nélkül.
        Assert.Equal(first[first.IndexOf("SELECT", StringComparison.Ordinal)..], Slice(0));
        Assert.Equal(second[second.IndexOf("SELECT", StringComparison.Ordinal)..], Slice(1));
        Assert.Equal(third.TrimStart(), Slice(2));
        Assert.Equal(sql.IndexOf("SELECT id", StringComparison.Ordinal), summary.Statements[1].TextStart);
        var rewrite = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault());
        var suggestion = Assert.Single(rewrite.SuggestCombinedStatement(sql, summary.Statements[1]));
        Assert.Contains("február🙂", suggestion.OriginalSql); Assert.Contains("február🙂", suggestion.SuggestedSql);
        Assert.DoesNotContain("első", suggestion.OriginalSql); Assert.DoesNotContain("harmadik", suggestion.OriginalSql);
        string Slice(int index) => sql.Substring(summary.Statements[index].TextStart!.Value, summary.Statements[index].TextLength);
    }

    [Fact]
    public void UnionRewriteAndDisplayFormattingKeepLiteralSemantics()
    {
        var rewrite = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault());
        var suggestion = Assert.IsType<SqlPlanVisualizer.Core.Models.SqlRewriteSuggestion>(rewrite.SuggestCombined(UnionSql));
        string formatted = SqlDisplayFormatter.Format(suggestion.SuggestedSql);
        var parsed = new PostgreSqlQueryParser().Parse(formatted);
        var constants = new List<string>();
        foreach (var entry in parsed.Walk())
        {
            if (entry.Node is A_Const { Sval: not null } constant) constants.Add(constant.Sval.Sval);
        }
        Assert.Contains("január", constants); Assert.Contains("február", constants);
        Assert.True(parsed.Stmts[0].Stmt.SelectStmt.All);
    }

    [Fact]
    public void UnicodeSyntaxErrorIsReportedWithoutAnsiMojibake()
    {
        var error = Assert.Throws<FormatException>(() => new PostgreSqlQueryParser().Parse("SELECT 1 WHERE true őű;"));
        Assert.Contains("őű", error.Message);
        Assert.DoesNotContain("�", error.Message);
    }

    [Fact]
    public void InvalidInputIsRejectedWithoutTruncationOrUnicodeReplacement()
    {
        foreach (string sql in new[] { "SELECT 1;\0DELETE FROM orders", "SELECT '" + (char)0xD800 + "'" })
        {
            Assert.Throws<FormatException>(() => new PostgreSqlQueryParser().Parse(sql));
            Assert.False(new PostgreSqlQueryService().ParseSummary(sql).IsSuccess);
        }
    }

    [Fact]
    public void InvalidUtf8ByteEscapeIsAReadableParseError()
    {
        Assert.Throws<FormatException>(() => new PostgreSqlQueryParser().Parse("SELECT E'\\xFF'"));
    }

    [Fact]
    public void NavigationConvertsByteOffsetsWithoutChangingOccurrenceLocations()
    {
        const string sql = "-- Árvíz🙂\nSELECT * FROM orders WHERE status LIKE 'fizetett';";
        var summary = new PostgreSqlQueryService().ParseSummary(sql);
        var occurrence = Assert.Single(Assert.Single(summary.Statements).LikeOccurrences);
        int characterOffset = sql.IndexOf("LIKE", StringComparison.Ordinal);
        Assert.Equal(Encoding.UTF8.GetByteCount(sql.AsSpan(0, characterOffset)), occurrence.SourceOffset);
        Assert.True(new Utf8OffsetMapper(sql).TryToCharOffset(occurrence.SourceOffset!.Value, out int converted));
        Assert.Equal(characterOffset, converted);
        Assert.Equal("LIKE", sql.Substring(converted, 4));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    [InlineData(6, 3)]
    [InlineData(7, 4)]
    public void OffsetConversionHandlesSupplementaryUnicode(int bytes, int characters)
    {
        Assert.True(new Utf8OffsetMapper("é🙂x").TryToCharOffset(bytes, out int actual));
        Assert.Equal(characters, actual);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    public void InvalidOrMidCharacterOffsetsAreNotUsedForNavigation(int bytes) =>
        Assert.False(new Utf8OffsetMapper("é🙂x").TryToCharOffset(bytes, out _));
}
