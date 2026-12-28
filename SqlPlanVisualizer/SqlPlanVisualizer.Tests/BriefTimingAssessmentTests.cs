using SqlPlanVisualizer.Core.Models;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class BriefTimingAssessmentTests
{
    [Theory]
    [InlineData(200, 100, "rövidebb", "csökkent", "kedvezőbbnek")]
    [InlineData(100, 200, "hosszabb", "nőtt", "eredeti változat megtartása")]
    public void DisplayAssessmentShowsMeasuredDirectionAndKeepsDetailsSeparate(double before, double after, string direction, string detailedDirection, string recommendation)
    {
        var comparison = Comparison(before, after);
        Assert.Contains(direction, comparison.DisplayTimingAssessment);
        Assert.Contains($"{before:N3} → {after:N3} ms", comparison.DisplayTimingAssessment);
        Assert.DoesNotContain("mérési pár", comparison.DisplayTimingAssessment);
        Assert.Contains("5 mérési pár", comparison.PerformanceAssessment);
        Assert.Contains(detailedDirection, comparison.PerformanceAssessment);
        Assert.Contains(recommendation, comparison.PerformanceAssessment);
        Assert.Contains("%", comparison.PerformanceAssessment);
        Assert.Contains("REPEATABLE READ", comparison.Execution!.Benchmark.Method);
    }

    [Fact]
    public void TinyTimesKeepTheAbsoluteScaleWithoutTheLongTechnicalParagraph()
    {
        var comparison = Comparison(.184, .115);
        Assert.Contains($"{37.5:N1}%", comparison.DisplayTimingAssessment);
        Assert.Contains("1 ms alatti", comparison.DisplayTimingAssessment);
        Assert.Contains("különbség időben nagyon kicsi", comparison.DisplayTimingAssessment);
        Assert.DoesNotContain("medián", comparison.DisplayTimingAssessment);
        Assert.True(comparison.DisplayTimingAssessment.Length < 200);
    }

    [Fact]
    public void OverlappingMeasurementsDoNotClaimAConfirmedImprovement()
    {
        var benchmark = new QueryBenchmark([new(1, true, 100, 50), new(2, false, 100, 70), new(3, true, 100, 110)]);
        var check = new QueryResultCheck(ResultCheckStatus.MatchingRows, "", 1, 1);
        string message = benchmark.BriefAssessment(check);
        Assert.Contains("nincs egyértelmű", benchmark.Assess(check));
        Assert.Contains("nincs egyértelmű különbség", message);
        Assert.Contains("újramérni", message);
        Assert.DoesNotContain("rövidebb", message);
    }

    [Theory]
    [InlineData(100, 99, "nincs egyértelmű különbség")]
    [InlineData(40.035, 40.044, "közel ugyanannyi")]
    [InlineData(0, 0, "túl közel vannak a nullához")]
    [InlineData(double.Epsilon, double.MaxValue, "nem számítható")]
    public void SmallOrUnusableChangesDoNotClaimSpeedup(double before, double after, string expected)
    {
        var comparison = Comparison(before, after);
        string message = comparison.DisplayTimingAssessment;
        if (expected == "közel ugyanannyi")
        {
            Assert.Contains("lényegében azonos", comparison.PerformanceAssessment);
            Assert.DoesNotContain("lassabb", comparison.PerformanceAssessment);
            Assert.DoesNotContain("gyorsabb", comparison.PerformanceAssessment);
        }
        else if (expected == "nincs egyértelmű különbség")
            Assert.Contains("nincs egyértelmű", comparison.PerformanceAssessment);
        Assert.Contains(expected, message);
        Assert.DoesNotContain("rövidebb", message);
        Assert.DoesNotContain("hosszabb", message);
        Assert.DoesNotContain("NaN", message);
        Assert.DoesNotContain("Infinity", message);
    }

    [Theory]
    [InlineData(ResultCheckStatus.Different, 1, "Az eredmények eltérnek")]
    [InlineData(ResultCheckStatus.NotChecked, 1, "Még nem igazolt")]
    [InlineData(ResultCheckStatus.Inconclusive, 1, "Még nem igazolt")]
    [InlineData(ResultCheckStatus.MatchingRows, 0, "Mindkét eredmény üres")]
    public void ResultCheckProblemsRemainVisible(ResultCheckStatus status, long rows, string expected)
    {
        var comparison = Comparison(100, 50, new(status, "", rows, rows));
        Assert.StartsWith(expected, comparison.DisplayTimingAssessment);
        if (status == ResultCheckStatus.Different)
        {
            Assert.Contains("használata nem javasolt", comparison.PerformanceAssessment);
            Assert.DoesNotContain("kedvezőbbnek", comparison.PerformanceAssessment);
        }
    }

    [Theory]
    [InlineData(ResultCheckStatus.Different, "Az eredmények eltérnek")]
    [InlineData(ResultCheckStatus.MatchingRows, "kívánt feladatot")]
    public void ExperimentalVariantsKeepTheMeaningCheck(ResultCheckStatus status, string expected)
    {
        var comparison = Comparison(100, 50, new(status, "", 1, 1));
        comparison = comparison with { Suggestion = comparison.Suggestion with { IsExperimental = true } };
        Assert.Contains("Kísérleti SQL", comparison.DisplayTimingAssessment);
        Assert.Contains(expected, comparison.DisplayTimingAssessment);
    }

    private static SqlRewriteComparison Comparison(double before, double after, QueryResultCheck? check = null)
    {
        var plan = new ExecutionPlan(1, new PlanNode());
        var original = new CombinedAnalysisResult(new(new SqlStatementSummary(), plan), [], []);
        var suggestion = new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" };
        return new(original, suggestion, plan, [], [], new() { StatementIndex = 1 })
        {
            Execution = new(check ?? new(ResultCheckStatus.MatchingRows, "", 1, 1),
                new QueryBenchmark(Enumerable.Range(1, 5).Select(i => new BenchmarkSample(i, i % 2 == 1, before, after))), "", "", DateTimeOffset.UtcNow)
        };
    }
}
