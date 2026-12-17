using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class RewritePresentationTests
{
    [Theory]
    [InlineData("SELECT x FROM t WHERE (x > 1 AND x < 10) AND y > 5")]
    [InlineData("SELECT a, sum(b) AS total FROM t WHERE x BETWEEN 1 AND 3 AND y > 2 GROUP BY a HAVING count(*) > 1 ORDER BY total DESC LIMIT 100 OFFSET 20000")]
    [InlineData("SELECT 'FROM, WHERE AND' AS text, \"odd,FROM\" FROM t WHERE x = $$AND FROM$$")]
    [InlineData("SELECT E'a\\\\b', 'it''s fine' FROM t WHERE EXISTS (SELECT 1 FROM u WHERE u.x=t.x AND u.y=2)")]
    [InlineData("WITH t AS (SELECT x, y FROM u WHERE x>1) SELECT x, y FROM t UNION ALL SELECT a, b FROM v")]
    public void Format_ImprovesLayoutWithoutChangingParsedSql(string sql)
    {
        var formatted = SqlDisplayFormatter.Format(sql);
        Assert.Contains("\n", formatted);
        Assert.Equal(Parser.Deparse(Parser.Parse(sql).Value!).Value, Parser.Deparse(Parser.Parse(formatted).Value!).Value);
        Assert.Equal(formatted, SqlDisplayFormatter.Format(formatted));
    }

    [Fact]
    public void Format_InvalidInputIsReturnedUnchanged() => Assert.Equal("SELECT FROM", SqlDisplayFormatter.Format("SELECT FROM"));

    [Theory]
    [InlineData("-- Kezdő megjegyzés 😀\nSELECT o.id, 'WHERE -- szöveg' FROM orders o /* belső */ WHERE o.id BETWEEN 1 AND 3; -- záró", "Kezdő megjegyzés 😀", "belső", "záró")]
    [InlineData("SELECT 1; -- második lekérdezés\nSELECT $$pontos; érték\r\n😀$$ AS text; /* vége */", "második lekérdezés", "vége")]
    [InlineData("/* csak megjegyzés 😀 */", "csak megjegyzés 😀")]
    public void FormatPreservesCommentsAndLiteralValues(string sql, params string[] comments)
    {
        string formatted = SqlDisplayFormatter.Format(sql);
        Assert.True(Parser.Parse(sql).GetValueOrThrow().EqualsIgnoringLocations(Parser.Parse(formatted).GetValueOrThrow()));
        Assert.All(comments, comment => Assert.Contains(comment, formatted));
        Assert.Equal(formatted, SqlDisplayFormatter.Format(formatted));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n")]
    [InlineData("SELECT 'nyitott")]
    [InlineData("SELECT 1\0; DELETE FROM orders")]
    public void FormatUnusableInputRemainsUnchanged(string sql) => Assert.Equal(sql, SqlDisplayFormatter.Format(sql));

    [Fact]
    public void FormatInvalidUnicodeRemainsUnchanged()
    {
        string sql = "SELECT '" + (char)0xd800 + "'";
        Assert.Equal(sql, SqlDisplayFormatter.Format(sql));
    }

    [Fact]
    public void DifferenceWarning_ExplainsNonDeterministicQueries()
    {
        var check = new QueryResultCheck(ResultCheckStatus.Different, "Eltérő sorok", 100, 100);
        Assert.Contains("random()", check.Description);
        Assert.Contains("önmagában nem bizonyít hibás átírást", check.Description);
    }

}
