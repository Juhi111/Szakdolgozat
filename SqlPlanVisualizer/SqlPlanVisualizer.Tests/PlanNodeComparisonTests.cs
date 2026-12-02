using System.Text.Json;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using Xunit;
namespace SqlPlanVisualizer.Tests;
public class PlanNodeComparisonTests
{
    private static PlanNode Scan(string table = "orders", string type = "Seq Scan") => new() { NodeType = type, RelationName = table };
    [Fact]
    public void UniqueStructureMatchesIgnoringMeasurementsAndWorksBothDirections()
    {
        var a = Scan();
        a.ActualLoops = 100;
        a.ActualTotalTime = 2;
        var b = Scan();
        b.ActualLoops = 1;
        b.ActualTotalTime = 1;
        var forward = PlanNodeComparison.Compare(a, b, a, true);
        var reverse = PlanNodeComparison.Compare(a, b, b, false);
        Assert.StartsWith("Azonos szerkezetű", forward.Title);
        Assert.Same(a, Assert.Single(reverse.Original));
        Assert.Same(b, Assert.Single(reverse.Suggested));
        Assert.Contains("kevesebbszer", forward.Explanation);
        Assert.Contains("nem csomópontonkénti mediánok", forward.Metrics);
    }
    [Fact]
    public void RepeatedNodesAreAGroupAndChangedFiltersAreNotExactMatches()
    {
        var a = Scan();
        var a2 = Scan();
        var b = Scan();
        var root = new PlanNode { NodeType = "Append", Children = [a, a2] };
        var group = PlanNodeComparison.Compare(root, b, a, true);
        Assert.Contains("nincs egyedi", group.Title);
        Assert.Equal(2, group.Original.Count);
        a.AdditionalProperties["Filter"] = JsonSerializer.SerializeToElement("id > 1");
        b.AdditionalProperties["Filter"] = JsonSerializer.SerializeToElement("id > 2");
        Assert.StartsWith("Lehetséges", PlanNodeComparison.Compare(a, b, a, true).Title);
    }
    [Fact]
    public void ChangedScanTypeIsOnlyPossibleAndDifferentTablesHaveNoMatch()
    {
        var a = Scan();
        var b = Scan(type: "Index Scan");
        var result = PlanNodeComparison.Compare(a, b, a, true);
        Assert.StartsWith("Lehetséges", result.Title);
        Assert.Contains("Seq Scan → Index Scan", result.Explanation);
        var missing = PlanNodeComparison.Compare(a, Scan("customers"), a, true);
        Assert.Empty(missing.Suggested);
        Assert.Contains("nincs adat", missing.Metrics);
    }
    [Fact]
    public void DifferentAliasesAreNotPairedInSelfJoins()
    {
        var a = Scan();
        var b = Scan();
        a.AdditionalProperties["Alias"] = JsonSerializer.SerializeToElement("a");
        b.AdditionalProperties["Alias"] = JsonSerializer.SerializeToElement("b");
        Assert.Empty(PlanNodeComparison.Compare(a, b, a, true).Suggested);
    }
}
