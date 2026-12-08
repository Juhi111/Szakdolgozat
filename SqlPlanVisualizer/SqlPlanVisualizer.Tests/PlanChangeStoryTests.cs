using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using Xunit;
namespace SqlPlanVisualizer.Tests;
public class PlanChangeStoryTests
{
    [Fact]
    public void ScanStrategiesAreGroupedByTableAndRetainBothSides()
    {
        var a = new PlanNode { NodeType = "Seq Scan", RelationName = "orders" };
        var b = new PlanNode { NodeType = "Bitmap Heap Scan", RelationName = "orders" };
        var story = Assert.Single(PlanChangeStory.Create(a, b));
        Assert.Contains("orders", story.Title);
        Assert.Equal("Seq Scan", story.Before);
        Assert.Same(a, Assert.Single(story.OriginalNodes));
        Assert.Same(b, Assert.Single(story.SuggestedNodes));
        Assert.Contains("index", story.Benefit);
        Assert.Contains("kevés találat", story.Benefit);
        Assert.Contains("felesleges olvasás", story.Benefit);
        Assert.DoesNotContain("A felsorolás", story.Explanation);
        Assert.DoesNotContain("A változásból önmagában", story.Explanation);
    }
    [Fact]
    public void JoinStrategiesAndRepeatedOperationsAreNotPairedIndividually()
    {
        var a = new PlanNode { NodeType = "Nested Loop", Children = [new() { NodeType = "Sort", Children = [new() { NodeType = "Sort" }] }] };
        var b = new PlanNode { NodeType = "Hash Join", Children = [new() { NodeType = "Sort" }] };
        var stories = PlanChangeStory.Create(a, b);
        Assert.Equal(2, stories.Count);
        Assert.Contains(stories, s => s.Before == "Nested Loop" && s.After == "Hash Join");
        Assert.Contains(stories, s => s.Before == "Sort (2 db)" && s.After == "Sort");
    }
    [Fact]
    public void UnchangedGroupsDoNotInventStructuralChange()
    {
        Assert.Empty(PlanChangeStory.Create(new()
        {
            NodeType = "Seq Scan",
            ActualLoops = 100
        }, new()
        {
            NodeType = "Seq Scan",
            ActualLoops = 1
        }));
    }

    [Fact]
    public void ScanGuideExplainsBothTheLargeTableCostAndTheIndexBenefit()
    {
        Assert.Contains("Nagy táblán", PlanOperatorGuide.Describe("Seq Scan"));
        Assert.Contains("Kis táblán", PlanOperatorGuide.Describe("Seq Scan"));
        Assert.Contains("indexszel", PlanOperatorGuide.Describe("Bitmap Heap Scan"));
        Assert.Contains("felesleges olvasást", PlanOperatorGuide.Describe("Bitmap Heap Scan"));
    }
}
