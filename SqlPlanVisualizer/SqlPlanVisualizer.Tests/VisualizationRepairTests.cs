using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using Xunit;
namespace SqlPlanVisualizer.Tests;

public class VisualizationRepairTests
{
    private static RewriteStepMeasurement Step(int index, double before, double after, ResultCheckStatus status = ResultCheckStatus.MatchingRows, long rows = 5) => new(index, "Lépés " + index, "SELECT 1", "SELECT 1",
        new(new(status, "Ellenőrzés", rows, rows), new(Enumerable.Range(1, 3).Select(i => new BenchmarkSample(i, true, before, after))), "", "", DateTimeOffset.UtcNow));
    [Fact]
    public void Ranking_ShowsRegressionsButDoesNotRecommendUncheckedOrEmptyResults()
    {
        var steps = new[] { Step(1, 100, 1, ResultCheckStatus.Different), Step(2, 20, 10), Step(3, 10, 20), Step(4, 200, 1, rows: 0) };
        Assert.Contains("Lépés 2", RewriteImpact.Summary(steps));
        Assert.Contains(RewriteImpact.Create(steps), i => i.SavedMilliseconds < 0 && !i.IsReduction);
        Assert.All(RewriteImpact.Create(steps), i => Assert.InRange(i.BarWidth, 0, 200));
        Assert.Null(RewriteImpact.Create([Step(5, 0, 0)]).Single().SavedPercent);
    }
    [Fact]
    public void WorkComparison_RejectsAmbiguousAndChangedPredicates()
    {
        PlanNode Scan() => new()
        {
            NodeType = "Seq Scan",
            RelationName = "events",
            ActualLoops = 1,
            ActualTotalTime = 10
        };
        var a = new PlanNode { NodeType = "Append", Children = [Scan(), Scan()] };
        Assert.Contains("nem találtunk", PlanWorkComparison.Describe(a, a));
        var old = Scan();
        var changed = Scan();
        changed.AdditionalProperties["Filter"] = System.Text.Json.JsonSerializer.SerializeToElement("id > 2");
        Assert.Contains("nem találtunk", PlanWorkComparison.Describe(old, changed));
        Assert.Contains("nem adhatók össze", PlanWorkComparison.Describe(old, old));
    }
    [Fact]
    public void Narrative_DoesNotInventMissingMetricsAndRecognizesUnexecutedNode()
    {
        Assert.Contains("Mért sorszám nincs", PlanNodeNarrative.Describe(new()
        {
            NodeType = "Sort"
        }));
        Assert.Contains("nem futott le", PlanNodeNarrative.Describe(new()
        {
            NodeType = "Sort",
            ActualLoops = 0
        }));
    }
}
