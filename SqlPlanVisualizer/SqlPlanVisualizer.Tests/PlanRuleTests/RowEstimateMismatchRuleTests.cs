using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.PlanRules;
using SqlPlanVisualizer.Core.Models;
using System.Text.Json;
using Xunit;

namespace SqlPlanVisualizer.Tests.PlanRuleTests
{
    public class RowEstimateMismatchRuleTests
    {
        [Fact]
        public void Analyze_LargeMismatch_ReturnsFindingForNode()
        {
            var node = new PlanNode
            {
                NodeType = "Seq Scan",
                PlanRows = 100,
                ActualRows = 10000,
                ActualLoops = 1
            };

            var rule = new RowEstimateMismatchRule(ratioThreshold: 10, differenceThreshold: 1000);

            var finding = Assert.Single(rule.Analyze(node));

            Assert.Equal("ROW_ESTIMATE_MISMATCH", finding.RuleId);
            Assert.Same(node, finding.Node);
            Assert.Contains("Seq Scan", finding.Description);

            var limitedScan = new PlanNode
            {
                NodeType = "Seq Scan",
                PlanRows = 100000,
                ActualRows = 10,
                ActualLoops = 1
            };

            limitedScan.AdditionalProperties["Parent Relationship"] =
                JsonSerializer.SerializeToElement("Outer");

            var limit = new PlanNode
            {
                NodeType = "Limit",
                ActualRows = 10,
                ActualLoops = 1
            };

            var limitContext = new PlanAnalysisContext(limit, 1);
            var scanContext = new PlanAnalysisContext(limitedScan, 1, limitContext);

            var contextRule = new RowEstimateMismatchRule(10, 1000);
            var limitedFinding = Assert.Single(contextRule.Analyze(limitedScan, scanContext));

            Assert.Contains("leállíthatta a sorok lekérését", limitedFinding.Description);

            var sort = new PlanNode
            {
                NodeType = "Sort",
                ActualLoops = 1
            };

            sort.AdditionalProperties["Parent Relationship"] =
                JsonSerializer.SerializeToElement("Outer");

            var sortContext = new PlanAnalysisContext(sort, 1, limitContext);
            var scanBelowSortContext = new PlanAnalysisContext(limitedScan, 1, sortContext);

            var sortedFinding = Assert.Single(contextRule.Analyze(limitedScan, scanBelowSortContext));

            Assert.DoesNotContain("leállíthatta a sorok lekérését", sortedFinding.Description);
        }

        [Theory]
        [InlineData(100000d, 1d, true)]
        [InlineData(100000d, 0d, false)]
        [InlineData(100d, 1d, false)]
        public void Analyze_ZeroRows_RequiresExecutionAndSignificantDifference(
            double estimated, double loops, bool expected)
        {
            var node = new PlanNode
            {
                NodeType = "Seq Scan",
                PlanRows = estimated,
                ActualRows = 0,
                ActualLoops = loops
            };
            node.AdditionalProperties["Parent Relationship"] = JsonSerializer.SerializeToElement("Outer");
            var parent = new PlanAnalysisContext(new PlanNode { NodeType = "Limit", ActualLoops = 1 }, 1);
            var context = new PlanAnalysisContext(node, 1, parent);

            var findings = new RowEstimateMismatchRule(10, 1000).Analyze(node, context);

            Assert.Equal(expected ? 1 : 0, findings.Count);
            if (expected)
            {
                Assert.Contains("arányt nem számítunk", findings[0].Description);
                Assert.Contains("leállíthatta a sorok lekérését", findings[0].Description);
            }
        }
    }
}
