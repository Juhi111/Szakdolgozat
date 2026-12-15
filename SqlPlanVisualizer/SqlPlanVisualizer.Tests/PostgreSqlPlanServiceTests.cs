using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class PostgreSqlPlanServiceTests
{
    [Fact]
    public void ParsePlans_PreservesNestedNodesTimesAndAdditionalProperties()
    {
        const string json = """
            [{"Plan":{"Node Type":"Sort","Sort Space Type":"Disk","Sort Space Used":2048,
                "Plans":[{"Node Type":"Seq Scan","Relation Name":"orders","Plan Rows":100}]},
              "Planning Time":0.5,"Execution Time":12.3}]
            """;
        var plan = Assert.Single(new PostgreSqlPlanService().ParsePlans(json));
        Assert.Equal(1, plan.PlanIndex);
        Assert.Equal((double?)0.5, plan.PlanningTime);
        Assert.Equal((double?)12.3, plan.ExecutionTime);
        var node = plan.Root;
        Assert.Equal("Sort", node.NodeType);
        var child = Assert.Single(node.Children);
        Assert.Equal("Seq Scan", child.NodeType);
        Assert.Equal("orders", child.RelationName);
        Assert.Empty(child.Children);
        Assert.True(PlanNodePropertyReader.TryReadString(node, "Sort Space Type", out var spaceType));
        Assert.Equal("Disk", spaceType);
        Assert.True(PlanNodePropertyReader.TryReadDouble(node, "Sort Space Used", out var spaceUsed));
        Assert.Equal(2048d, spaceUsed);
        Assert.False(PlanNodePropertyReader.TryReadDouble(node, "Sort Space Type", out _));
        Assert.False(PlanNodePropertyReader.TryReadString(node, "Missing Field", out _));
    }
}
