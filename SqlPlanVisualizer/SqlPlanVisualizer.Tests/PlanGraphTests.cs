using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class PlanGraphTests
{
    [Fact]
    public void Layout_PreservesAllEdgesAndPathsWithoutSameLevelOverlap()
    {
        var root = new PlanNode { NodeType = "Hash Join", Children = [new() { NodeType = "Seq Scan" }, new() { NodeType = "Hash", Children = [new() { NodeType = "Seq Scan" }] }] };
        var graph = PlanGraph.Build(root);
        Assert.Equal(4, graph.Nodes.Count);
        Assert.Equal(3, graph.Edges.Count);
        Assert.Contains(graph.Nodes, n => n.Path == "1.2.1");
        foreach (var edge in graph.Edges)
            Assert.True(edge.Child.Y > edge.Parent.Y + PlanGraph.CardHeight);
        foreach (var level in graph.Nodes.GroupBy(n => n.Y))
        {
            var sorted = level.OrderBy(n => n.X).ToArray();
            for (int i = 1; i < sorted.Length; i++)
                Assert.True(sorted[i].X >= sorted[i - 1].X + PlanGraph.CardWidth);
        }
    }

    [Fact]
    public void Collapse_DoesNotMutatePlanAndKeepsStablePaths()
    {
        var child = new PlanNode { Children = [new()] };
        var root = new PlanNode { Children = [child, new()] };
        var graph = PlanGraph.Build(root, new HashSet<PlanNode> { child });
        Assert.Equal(3, graph.Nodes.Count);
        Assert.Single(child.Children);
        Assert.Contains(graph.Nodes, n => n.Node == child && n.Path == "1.1" && n.Collapsed);
        Assert.Equal(4, PlanGraph.Build(root).Nodes.Count);
    }

    [Fact]
    public void SingleUnknownNode_StillHasUsableLayoutAndHonestExplanation()
    {
        var graph = PlanGraph.Build(new()
        {
            NodeType = "Future Operator"
        });
        Assert.Single(graph.Nodes);
        Assert.Empty(graph.Edges);
        Assert.True(graph.Width > PlanGraph.CardWidth);
        Assert.Contains("még nincs", PlanOperatorGuide.Describe("Future Operator"));
    }
    [Fact]
    public void StructuralComparison_CountsRepeatedOperatorsWithoutInventingNodePairs()
    {
        var before = new PlanNode { NodeType = "Sort", Children = [new() { NodeType = "Seq Scan", RelationName = "events" }, new() { NodeType = "Seq Scan", RelationName = "events" }] };
        var after = new PlanNode { NodeType = "Seq Scan", RelationName = "events" };
        Assert.Equal(1, PlanStructureComparison.Counts(before)["Sort"]);
        Assert.Equal(2, PlanStructureComparison.Counts(before)["Seq Scan • events"]);
        Assert.Equal(1, PlanStructureComparison.Counts(after)["Seq Scan • events"]);
        Assert.Contains("Sort", PlanStructureComparison.ChangedKeys(before, after));
        Assert.Contains("Seq Scan • events", PlanStructureComparison.ChangedKeys(before, after));
        Assert.Empty(PlanStructureComparison.ChangedKeys(before, before));
    }
}
