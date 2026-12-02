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
    [InlineData(171.462, 211.099, "nőtt", "eredeti változat megtartása")]
    [InlineData(200, 100, "csökkent", "kedvezőbbnek")]
    public void Assessment_ExplainsDirectionAndRecommendation(double before, double after, string direction, string recommendation)
    {
        var benchmark = new QueryBenchmark([new(1, true, before, after), new(2, false, before, after), new(3, true, before, after)]);
        var text = benchmark.Assess(new(ResultCheckStatus.MatchingRows, ""));
        Assert.Contains(direction, text);
        Assert.Contains(recommendation, text);
        Assert.Contains("%", text);
        var different = benchmark.Assess(new(ResultCheckStatus.Different, ""));
        Assert.Contains("használata nem javasolt", different);
        Assert.DoesNotContain("kedvezőbbnek", different);
    }

    [Fact]
    public void EmptyResults_AreNotPresentedAsMeaningfulVerification()
    {
        var check = new QueryResultCheck(ResultCheckStatus.MatchingRows, "Egyező sorok", 0, 0);
        Assert.Contains("üres eredményt", check.Description);
        Assert.DoesNotContain("Egyező sorok", check.Description);
        var benchmark = new QueryBenchmark([new(1, true, 100, 10), new(2, false, 100, 10), new(3, true, 100, 10)]);
        Assert.Contains("nem ítélhető meg", benchmark.Assess(check));
        Assert.DoesNotContain("kedvezőbbnek", benchmark.Assess(check));
    }

    [Fact]
    public void RoundedZeroDifference_DoesNotSayZeroPercentSlower()
    {
        var benchmark = new QueryBenchmark([new(1, true, 40.035, 40.044), new(2, false, 40.035, 40.044), new(3, true, 40.035, 40.044)]);
        string text = benchmark.Assess(new(ResultCheckStatus.MatchingRows, "", 100, 100));
        Assert.Contains("lényegében azonos", text);
        Assert.DoesNotContain("lassabb", text);
        Assert.DoesNotContain("gyorsabb", text);
    }

    [Fact]
    public void DifferenceWarning_ExplainsNonDeterministicQueries()
    {
        var check = new QueryResultCheck(ResultCheckStatus.Different, "Eltérő sorok", 100, 100);
        Assert.Contains("random()", check.Description);
        Assert.Contains("önmagában nem bizonyít hibás átírást", check.Description);
    }

    [Fact]
    public void Assessment_OverlapOrSmallChangesDoNotPromiseImprovement()
    {
        var overlap = new QueryBenchmark([new(1, true, 100, 50), new(2, false, 100, 70), new(3, true, 100, 110)]);
        Assert.Contains("nincs egyértelmű", overlap.Assess(new(ResultCheckStatus.MatchingRows, "")));
        var small = new QueryBenchmark([new(1, true, 100, 99), new(2, false, 100, 99), new(3, true, 100, 99)]);
        Assert.Contains("nincs egyértelmű", small.Assess(new(ResultCheckStatus.MatchingRows, "")));
    }
}
