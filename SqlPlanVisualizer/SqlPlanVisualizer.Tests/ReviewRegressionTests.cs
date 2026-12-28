using System.Text.Json;
using SqlPlanVisualizer.Core.Analysis.CombinedRules;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class ReviewRegressionTests
{
    [Fact]
    public void SuggestedVisualizationUsesItsOwnQueryStructure()
    {
        var parser = new PostgreSqlQueryService();
        const string before = "SELECT DISTINCT id, sum(q) FROM orders GROUP BY id";
        const string after = "SELECT id, sum(q) FROM orders GROUP BY id";
        var node = new PlanNode { NodeType = "Aggregate" };
        node.AdditionalProperties["Strategy"] = JsonSerializer.SerializeToElement("Hashed");
        var plan = new ExecutionPlan(1, node);
        var original = new CombinedAnalysisResult(new(parser.ParseSummary(before).Statements[0], plan), [], []);
        var findings = new[] { new PlanAnalysisFinding(node) { RuleId = "HASH_AGGREGATE_SPILL" } };
        var suggested = parser.ParseSummary(after).Statements[0];
        var comparison = new SqlRewriteComparison(original, new() { RuleId = "test", Title = "test", Explanation = "", Preconditions = "", OriginalSql = before, SuggestedSql = after }, plan, [], findings, suggested);
        Assert.Same(suggested, comparison.SuggestedVisualization.Pair.Statement);
        Assert.Equal("GROUP_BY_WITH_SPILL", Assert.Single(new SetReductionWithSpillRule().Analyze(comparison.SuggestedVisualization)).RuleId);
        Assert.True(original.Pair.Statement.TopLevelQuery!.HasDistinct);
    }

    [Fact]
    public void FillingMissingArgumentsKeepsManualValuesAndRejectsConflictingSamples()
    {
        string?[] seeds = ["'completed'", null];
        IReadOnlyDictionary<int, string>[] samples = [new Dictionary<int, string> { [0] = "'pending'", [1] = "'2025-01-01'" }];
        Assert.Empty(RoutineParameterSuggestionService.Candidates(seeds, samples, [0]));
        Assert.Equal("'pending'", Assert.Single(RoutineParameterSuggestionService.Candidates(seeds, samples, []))[0]);
        samples = [new Dictionary<int, string> { [0] = "'completed'", [1] = "'2025-01-02'" }];
        Assert.Equal(new[] { "'completed'", "'2025-01-02'" }, Assert.Single(RoutineParameterSuggestionService.Candidates(seeds, samples, [0])));
        Assert.Null(seeds[1]);
    }
}
