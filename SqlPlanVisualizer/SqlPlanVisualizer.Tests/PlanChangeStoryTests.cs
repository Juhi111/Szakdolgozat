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

    [Theory]
    [InlineData("sales", "archive", "o", "o")]
    [InlineData("public", "public", "parent", "child")]
    public void SameTableNamesFromDifferentSchemasOrAliasesDoNotHideExchangedScanStrategies(string schemaA, string schemaB, string aliasA, string aliasB)
    {
        PlanNode Scan(string type, string schema, string alias)
        {
            var node = new PlanNode { NodeType = type, RelationName = "orders" };
            node.AdditionalProperties["Schema"] = System.Text.Json.JsonSerializer.SerializeToElement(schema);
            node.AdditionalProperties["Alias"] = System.Text.Json.JsonSerializer.SerializeToElement(alias);
            return node;
        }
        var firstBefore = Scan("Seq Scan", schemaA, aliasA);
        var firstAfter = Scan("Index Scan", schemaA, aliasA);
        var secondBefore = Scan("Index Scan", schemaB, aliasB);
        var secondAfter = Scan("Seq Scan", schemaB, aliasB);
        var stories = PlanChangeStory.Create(new() { NodeType = "Append", Children = [firstBefore, secondBefore] },
            new() { NodeType = "Append", Children = [firstAfter, secondAfter] });
        Assert.Equal(2, stories.Count);
        var first = Assert.Single(stories, story => story.OriginalNodes.Contains(firstBefore));
        Assert.Same(firstAfter, Assert.Single(first.SuggestedNodes));
        Assert.Contains(schemaA + ".orders", first.Title);
        Assert.Contains(aliasA, first.Title);
        var second = Assert.Single(stories, story => story.OriginalNodes.Contains(secondBefore));
        Assert.Same(secondAfter, Assert.Single(second.SuggestedNodes));
        Assert.NotEqual(first.Title, second.Title);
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
