using System.Text.Json;
using SqlPlanVisualizer.Core.Analysis.PlanRules;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using Xunit;

namespace SqlPlanVisualizer.Tests.PlanRuleTests;

public class PlanStorageRuleTests
{
    [Fact]
    public void SortSpill_ReportsDiskAndWorkerStorageButNotMemory()
    {
        var node = Node("Sort", """{"Sort Space Type":"Disk","Sort Space Used":2048}""");
        var rule = new SortSpillRule();
        AssertFinding(rule, node, "SORT_SPILL");
        Set(node, "Sort Space Type", "Memory");
        Assert.Empty(rule.Analyze(node));
        SetWorkers(node, """[{"Worker Number":0,"Sort Space Type":"Disk","Sort Space Used":1024},{"Worker Number":1,"Sort Space Type":"Disk","Sort Space Used":2048}]""");
        AssertWorkerFinding(rule, node, 0, 1);
    }

    [Fact]
    public void HashAggregateSpill_ReportsPositiveDiskUsageOnNodeOrWorker()
    {
        var node = Node("Aggregate", """{"Strategy":"Hashed","Disk Usage":4096}""");
        var rule = new HashAggregateSpillRule();
        AssertFinding(rule, node, "HASH_AGGREGATE_SPILL");
        Set(node, "Disk Usage", 0);
        Assert.Empty(rule.Analyze(node));
        SetWorkers(node, """[{"Worker Number":0,"Disk Usage":4096}]""");
        AssertWorkerFinding(rule, node, 0);
    }

    [Fact]
    public void LossyBitmapScan_ReportsLossyBlocksOnNodeOrWorker()
    {
        var node = Node("Bitmap Heap Scan", """{"Lossy Heap Blocks":200,"Exact Heap Blocks":50}""");
        var rule = new LossyBitmapHeapScanRule();
        AssertFinding(rule, node, "LOSSY_BITMAP_HEAP_SCAN");
        Set(node, "Lossy Heap Blocks", 0);
        Assert.Empty(rule.Analyze(node));
        SetWorkers(node, """[{"Worker Number":0,"Lossy Heap Blocks":100,"Exact Heap Blocks":25}]""");
        AssertWorkerFinding(rule, node, 0);
    }

    [Fact]
    public void IntermediateStorageSpill_ReportsDiskButNotMemoryOrMissingData()
    {
        var node = Node("Materialize", """{"Storage":"Disk","Maximum Storage":5736}""");
        node.ActualRows = 50000;
        node.ActualLoops = 1;
        var rule = new IntermediateStorageSpillRule();
        Assert.Contains("Materialize", AssertFinding(rule, node, "INTERMEDIATE_STORAGE_SPILL").Description);
        Set(node, "Storage", "Memory");
        Assert.Empty(rule.Analyze(node));
        node.AdditionalProperties.Clear();
        Assert.Empty(rule.Analyze(node));
    }

    private static PlanNode Node(string type, string properties)
    {
        var node = new PlanNode { NodeType = type };
        foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(properties)!)
            node.AdditionalProperties[key] = value;
        return node;
    }

    private static void Set(PlanNode node, string key, object value) => node.AdditionalProperties[key] = JsonSerializer.SerializeToElement(value);
    private static void SetWorkers(PlanNode node, string json) => node.AdditionalProperties["Workers"] = JsonSerializer.Deserialize<JsonElement>(json);
    private static PlanAnalysisFinding AssertFinding(IPlanAnalysisRule rule, PlanNode node, string id)
    {
        var finding = Assert.Single(rule.Analyze(node));
        Assert.Equal(id, finding.RuleId);
        Assert.Same(node, finding.Node);
        return finding;
    }

    private static void AssertWorkerFinding(IPlanAnalysisRule rule, PlanNode node, params int[] workers)
    {
        var finding = Assert.Single(rule.Analyze(node));
        Assert.Same(node, finding.Node);
        Assert.All(workers, worker => Assert.Contains($"Worker {worker}", finding.Description));
    }
}
