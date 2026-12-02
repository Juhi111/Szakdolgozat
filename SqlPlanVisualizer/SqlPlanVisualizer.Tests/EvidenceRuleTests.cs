using System.Text.Json;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.PlanRules;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Analysis.CombinedRules;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class EvidenceRuleTests
{
    private static void Set(PlanNode node, string key, object value) => node.AdditionalProperties[key] = JsonSerializer.SerializeToElement(value);
    private static PlanNode Subplan()
    {
        var n = new PlanNode { NodeType = "Aggregate", ActualLoops = 1000, ActualTotalTime = .1 };
        Set(n, "Parent Relationship", "SubPlan");
        Set(n, "Subplan Name", "SubPlan 1");
        return n;
    }

    [Theory]
    [InlineData("Hash Join", "Rows Removed by Join Filter", "HIGH_JOIN_FILTER_REMOVAL")]
    [InlineData("Bitmap Heap Scan", "Rows Removed by Index Recheck", "HIGH_INDEX_RECHECK_REMOVAL")]
    public void Removal_UsesLoopsOnceAndKeepsStructuredEvidence(string type, string field, string id)
    {
        var node = new PlanNode { NodeType = type, ActualRows = 1, ActualLoops = 100 };
        Set(node, field, 100);
        Set(node, "Workers", new[] { new Dictionary<string, double> { [field] = 900 } });
        var finding = Assert.Single(new AdditionalRemovalRule().Analyze(node));
        Assert.Equal(id, finding.RuleId);
        Assert.Equal(10000, finding.Assessment!.Evidence.Last().Value);
        node.ActualLoops = 0;
        Assert.Empty(new AdditionalRemovalRule().Analyze(node));
        node.ActualLoops = null;
        Assert.Empty(new AdditionalRemovalRule().Analyze(node));
        node.ActualLoops = 99;
        Assert.Empty(new AdditionalRemovalRule().Analyze(node));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidThresholds_AreRejected(double value) => Assert.Throws<ArgumentOutOfRangeException>(() => new AdditionalRemovalRule(value));

    [Fact]
    public void Removal_MissingTextNegativeOverflowAndWrongOperator_DoNotWarn()
    {
        var n = new PlanNode { NodeType = "Hash Join", ActualLoops = 100 };
        foreach (object v in new object[] { "10000", -1, 0 })
        {
            Set(n, "Rows Removed by Join Filter", v);
            Assert.Empty(new AdditionalRemovalRule().Analyze(n));
        }
        n.ActualLoops = double.MaxValue;
        Set(n, "Rows Removed by Join Filter", double.MaxValue);
        Assert.Empty(new AdditionalRemovalRule().Analyze(n));
        n.ActualLoops = 100;
        n.NodeType = "Seq Scan";
        Set(n, "Rows Removed by Join Filter", 10000);
        Assert.Empty(new AdditionalRemovalRule().Analyze(n));
    }

    [Fact]
    public void Subplan_MustActuallyRepeatEnoughWork()
    {
        var n = Subplan();
        Assert.Single(new RepeatedSubplanRule().Analyze(n));
        Set(n, "Parent Relationship", "InitPlan");
        Assert.Empty(new RepeatedSubplanRule().Analyze(n));
        Set(n, "Parent Relationship", "SubPlan");
        n.ActualLoops = 99;
        Assert.Empty(new RepeatedSubplanRule().Analyze(n));
        n.ActualLoops = 1000;
        n.ActualTotalTime = .001;
        Assert.Empty(new RepeatedSubplanRule().Analyze(n));
        n.ActualTotalTime = double.NaN;
        Assert.Empty(new RepeatedSubplanRule().Analyze(n));
    }

    [Theory]
    [InlineData("SELECT (SELECT count(*) FROM lab.orders o WHERE o.customer_id=c.id) FROM lab.customers c", 1)]
    [InlineData("SELECT (SELECT count(*) FROM lab.orders o WHERE o.id=1) FROM lab.customers c", 0)]
    [InlineData("SELECT (SELECT count(*) FROM lab.orders c WHERE c.id=1) FROM lab.customers c", 0)]
    [InlineData("SELECT (SELECT count(*) FROM lab.orders o WHERE customer_id=id) FROM lab.customers c", 0)]
    [InlineData("SELECT (SELECT (SELECT c.id) FROM lab.orders o) FROM lab.customers c", 0)]
    [InlineData("WITH c AS (SELECT * FROM lab.customers) SELECT (SELECT count(*) FROM lab.orders o WHERE o.customer_id=c.id) FROM c", 0)]
    public void ScalarCollector_RespectsScopeAndDoesNotGuessUnqualifiedReferences(string sql, int expected)
    {
        var summary = new PostgreSqlQueryService().ParseSummary(sql);
        Assert.True(summary.IsSuccess, summary.ErrorMessage);
        var findings = new CorrelatedScalarSubqueryRule().Analyze(Assert.Single(summary.Statements));
        Assert.Equal(expected, findings.Count);
    }

    [Fact]
    public void ScalarPlanLink_RequiresExactOutputPositionAndUniqueName()
    {
        var statement = new PostgreSqlQueryService().ParseSummary("SELECT (SELECT count(*) FROM lab.orders o WHERE o.customer_id=c.id) FROM lab.customers c").Statements[0];
        var root = new PlanNode { NodeType = "Seq Scan", Children = [Subplan()] };
        Set(root, "Output", new[] { "(SubPlan 1)" });
        var findings = new PlanAnalysisService([new RepeatedSubplanRule()]).Analyze([root]);
        var result = new CombinedAnalysisResult(new(statement, new(1, root)), new CorrelatedScalarSubqueryRule().Analyze(statement), findings);
        var rule = new CorrelatedScalarWithRepeatedSubplanRule();
        var match = Assert.Single(rule.Analyze(result));
        Assert.Equal("1.1", match.Assessment!.NodePath);
        Assert.Equal(EvidenceConfidence.SupportedAssociation, match.Assessment.Confidence);
        Set(root, "Output", new[] { "(SubPlan 2)" });
        Assert.Empty(rule.Analyze(result));
        Set(root, "Output", new[] { "(SubPlan 1)", "id" });
        Assert.Empty(rule.Analyze(result));
        root.AdditionalProperties.Remove("Output");
        Assert.Empty(rule.Analyze(result));
    }

    [Fact]
    public void Timing_UsesTopLevelFieldsAndCorrectDenominators()
    {
        var plan = new PostgreSqlPlanService().ParsePlans("""
            [{"Plan":{"Node Type":"Result"},"Planning Time":40,"Execution Time":100,"JIT":{"Timing":{"Total":25}}}]
            """)[0];
        Assert.Equal(25, plan.JitTime);
        var findings = new PlanAnalysisService([]).AnalyzePlans([plan]);
        Assert.Equal(2, findings.Count);
        Assert.Contains(findings, f => f.RuleId == "HIGH_PLANNING_SHARE");
        Assert.Contains(findings, f => f.RuleId == "HIGH_JIT_SHARE");
        var history = new AnalysisHistoryMapper().Map(new(new(new()
        {
            StatementIndex = 1
        }, plan), [], findings), false, null, null);
        var copy = JsonSerializer.Deserialize<SqlPlanVisualizer.Core.Models.History.AnalysisHistoryEntry>(JsonSerializer.Serialize(history))!;
        Assert.All(copy.PlanFindings, f => Assert.NotEmpty(f.Assessment!.Evidence));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(100d, null, 50d)]
    [InlineData(1d, 2d, 1d)]
    [InlineData(-10d, 100d, -1d)]
    [InlineData(0d, 100d, 101d)]
    [InlineData(10d, 0d, 10d)]
    public void Timing_MissingTinyOrInconsistentDataDoesNotWarn(double? planning, double? execution, double? jit)
    {
        var plan = new ExecutionPlan(1, new()) { PlanningTime = planning, ExecutionTime = execution, JitTime = jit };
        Assert.Empty(PlanTimingAnalysis.Analyze(plan));
    }

    [Fact]
    public void ParallelJit_IsNotInterpretedAsWallClockShare()
    {
        var root = new PlanNode { NodeType = "Gather" };
        Assert.Empty(PlanTimingAnalysis.Analyze(new(1, root)
        {
            ExecutionTime = 100,
            JitTime = 80
        }));
    }

    [Fact]
    public void RuleCatalog_IdsAreUniqueAndEachContractIsComplete()
    {
        Assert.Equal(RuleCatalog.Entries.Count, RuleCatalog.Entries.Select(r => r.RuleId).Distinct().Count());
        Assert.All(RuleCatalog.Entries, r => { Assert.NotEmpty(r.Detection); Assert.NotEmpty(r.Suppression); Assert.NotEmpty(r.RewriteConditions); Assert.NotEmpty(r.PlanEvidence); Assert.StartsWith("https://www.postgresql.org/", r.DocumentationUrl); });
    }

    [Fact]
    public void RecordedRealPlans_ExerciseTheOfflineWorkflow()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "TestData", "Evidence");
        var sql = File.ReadAllText(Path.Combine(directory, "03-correlated-subquery.sql"));
        var statement = new PostgreSqlQueryService().ParseSummary(sql).Statements[0];
        var plan = new PostgreSqlPlanService().ParsePlans(File.ReadAllText(Path.Combine(directory, "03-correlated-subquery.explain.json")))[0];
        var findings = new PlanAnalysisService([new RepeatedSubplanRule()]).AnalyzePlans([plan]);
        var result = new CombinedAnalysisService(CombinedRuleFactory.CreateDefault()).Analyze(new(statement, plan),
            new CorrelatedScalarSubqueryRule().Analyze(statement), findings);
        Assert.Contains(result.CombinedFindings, f => f.RuleId == "CORRELATED_SCALAR_WITH_REPEATED_SUBPLAN");
        plan = new PostgreSqlPlanService().ParsePlans(File.ReadAllText(Path.Combine(directory, "04-join-filter.explain.json")))[0];
        Assert.Contains(new PlanAnalysisService([new AdditionalRemovalRule()]).AnalyzePlans([plan]), f => f.RuleId == "HIGH_JOIN_FILTER_REMOVAL");
    }
}
