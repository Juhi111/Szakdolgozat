using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using System.Text.Json;
using Xunit;
namespace SqlPlanVisualizer.Tests;

public class PlanChangeCardTests
{
    [Theory]
    [InlineData("Seq Scan", "orders", null)]
    [InlineData("Bitmap Index Scan", null, "orders_idx")]
    public void ComparisonSeparatesSchemasButStillGroupsAliases(string nodeType, string? relation, string? index)
    {
        PlanNode Node(string schema, string alias)
        {
            var node = new PlanNode { NodeType = nodeType, RelationName = relation };
            node.AdditionalProperties["Schema"] = JsonSerializer.SerializeToElement(schema);
            node.AdditionalProperties["Alias"] = JsonSerializer.SerializeToElement(alias);
            if (index is not null) node.AdditionalProperties["Index Name"] = JsonSerializer.SerializeToElement(index);
            return node;
        }

        var before = Node("public", "original");
        var after = Node("archive", "suggested");
        Assert.Equal(2, PlanStructureComparison.ChangedKeys(before, after).Count);
        var cards = PlanChangeCard.Create(before, after);
        Assert.Equal(2, cards.Count);
        Assert.All(cards, card => Assert.True(card.IsStructuralChange));
        Assert.True(Assert.Single(Assert.Single(cards, card => card.Title.Contains("public")).Bars).IsOriginal);
        Assert.False(Assert.Single(Assert.Single(cards, card => card.Title.Contains("archive")).Bars).IsOriginal);

        after = Node("public", "another_alias");
        Assert.Empty(PlanStructureComparison.ChangedKeys(before, after));
        var unchanged = Assert.Single(PlanChangeCard.Create(before, after));
        Assert.False(unchanged.IsStructuralChange);
        Assert.Equal(2, unchanged.Bars.Count);
    }

    [Fact]
    public void RemovedSortAndNewJoinHaveSeparateBarsWithoutInventingCounterpart()
    {
        var before = new PlanNode { NodeType = "Sort", ActualTotalTime = 100, ActualLoops = 1, Children = [new() { NodeType = "Seq Scan", RelationName = "orders", ActualTotalTime = 20, ActualLoops = 1 }] };
        var after = new PlanNode { NodeType = "Hash Join", ActualTotalTime = 10, ActualLoops = 1 };
        var cards = PlanChangeCard.Create(before, after);
        var removed = Assert.Single(cards, c => c.Title.StartsWith("Sort"));
        Assert.Contains("Elhagyott", removed.Title);
        Assert.True(Assert.Single(removed.Bars).IsOriginal);
        Assert.Equal(300, removed.Bars[0].Width);
        Assert.False(Assert.Single(Assert.Single(cards, c => c.Title.StartsWith("Hash Join")).Bars).IsOriginal);
        Assert.Contains("nem azonos", removed.Explanation);
    }
    [Fact]
    public void DuplicateOperatorsKeepIndividualPathsAndMissingTimeIsNotZero()
    {
        var root = new PlanNode { NodeType = "Append", Children = [new() { NodeType = "Sort" }, new() { NodeType = "Sort", ActualTotalTime = 0, ActualLoops = 0 }] };
        var group = Assert.Single(PlanChangeCard.Create(root, root), c => c.Title.StartsWith("Sort"));
        Assert.Equal(4, group.Bars.Count);
        Assert.DoesNotContain("1.1", group.Bars[0].Label);
        Assert.Contains("nincs adat", group.Bars[0].Metrics);
        Assert.Contains("0,000 ms", group.Bars[1].Metrics);
        Assert.All(group.Bars, b => Assert.Equal(0, b.Width));
    }
    [Fact]
    public void AssessmentDescribesTimeReductionRatherThanAmbiguousSpeedPercentage()
    {
        var benchmark = new QueryBenchmark(Enumerable.Range(1, 5).Select(i => new BenchmarkSample(i, true, 873.306, 12.929)));
        string text = benchmark.Assess(new(ResultCheckStatus.MatchingRows, "OK", 5, 5));
        Assert.Contains("csökkent", text);
        Assert.Contains("5 mérési pár", text);
        Assert.DoesNotContain("gyorsabb", text);
    }
}
