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

    [Fact]
    public void DifferenceWarning_ExplainsNonDeterministicQueries()
    {
        var check = new QueryResultCheck(ResultCheckStatus.Different, "Eltérő sorok", 100, 100);
        Assert.Contains("random()", check.Description);
        Assert.Contains("önmagában nem bizonyít hibás átírást", check.Description);
    }

}
