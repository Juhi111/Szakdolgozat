using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class DiagnosticsViewModelTests
{
    [Fact]
    public void LiveResultShowsLinkedMetadataWithoutChangingOtherOccurrences()
    {
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, new())),
            [new() { StatementIndex = 1, RuleId = "FUNCTION_ON_COLUMN", SourceOffset = 10 },
                new() { StatementIndex = 1, RuleId = "FUNCTION_ON_COLUMN", SourceOffset = 40 },
                new() { StatementIndex = 1, RuleId = "DISTINCT_USAGE", SourceOffset = 7 }], []);
        result.SetIndexAssessment(new(DateTimeOffset.UtcNow, "teszt", [new("lab.customers", "Meglévő jelölt", "idx_lower")
        { RelatedSqlRuleId = "FUNCTION_ON_COLUMN", SqlSourceOffset = 10 }], []));
        var vm = new DiagnosticsViewModel();
        vm.Show(result);
        Assert.Contains("idx_lower", vm.Items[0].EvidenceDescription);
        Assert.DoesNotContain("idx_lower", vm.Items[1].EvidenceDescription);
        Assert.True(vm.Items[2].IsInformational);
        Assert.False(vm.Items[0].IsInformational);
        Assert.All(result.SqlFindings, f => Assert.Null(f.Assessment));
    }

    [Fact]
    public void DisplaysBothVariantsAndEveryFindingCategory()
    {
        var original = Result();
        var suggested = Result();
        var vm = new DiagnosticsViewModel();
        vm.Show(original, suggested);
        Assert.Equal(6, vm.Items.Count);
        Assert.Equal(3, vm.Items.Count(i => i.Variant == "Eredeti"));
        Assert.Equal(3, vm.Items.Count(i => i.Variant == "Javasolt"));
        vm.CategoryFilter = "Összekapcsolt";
        Assert.Equal(2, vm.VisibleItems.Count());
        Assert.Contains("SQL: SQL megfigyelés", vm.VisibleItems.First().Description);
    }

    [Fact]
    public void NodeNavigationKeepsExactResultAndNodeIdentity()
    {
        var original = Result();
        var suggested = Result(); // Azonos műveletnév, eltérő objektum.
        var vm = new DiagnosticsViewModel();
        vm.Show(original, suggested);
        (CombinedAnalysisResult Result, PlanNode Node)? chosen = null;
        vm.NodeRequested += (result, node) => chosen = (result, node);
        vm.Items.Single(i => i.Variant == "Javasolt" && i.Category == "Terv").ShowNodeCommand.Execute(null);
        Assert.Same(suggested, chosen!.Value.Result);
        Assert.Same(suggested.Pair.Plan.Root.Children[0], chosen.Value.Node);
        vm.Items.Single(i => i.Variant == "Eredeti" && i.Category == "Összekapcsolt").ShowNodeCommand.Execute(null);
        Assert.Same(original, chosen.Value.Result);
        Assert.Same(original.Pair.Plan.Root.Children[0], chosen.Value.Node);
    }

    [Fact]
    public void ForeignPlanNodeCannotNavigateByMatchingOperatorName()
    {
        var node = new PlanNode { NodeType = "Seq Scan" };
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, node)), [],
            [new(new PlanNode { NodeType = "Seq Scan" }) { RuleId = "foreign", PlanIndex = 1 }]);
        var vm = new DiagnosticsViewModel();
        vm.Show(result);
        Assert.False(Assert.Single(vm.Items).HasNode);
    }

    [Fact]
    public void SqlOnlyAndKnowledgeLinkWorkWithoutPlanAndStaleItemsStopNavigating()
    {
        var vm = new DiagnosticsViewModel();
        vm.ShowSql(new SqlDocumentAnalysis(new(), [new() { StatementIndex = 1, RuleId = "SELECT_STAR", Title = "Minden oszlop" }]));
        var item = Assert.Single(vm.Items);
        Assert.False(item.HasNode);
        string? rule = null;
        vm.RuleRequested += value => rule = value;
        item.OpenKnowledgeCommand.Execute(null);
        Assert.Equal("SELECT_STAR", rule);
        vm.Clear();
        rule = null;
        item.OpenKnowledgeCommand.Execute(null);
        Assert.Null(rule);
        Assert.False(vm.HasFindings);
        Assert.Contains("Még nincs", vm.Summary);
        vm.ShowSql(new(new(), []));
        Assert.Contains("nem bizonyít", vm.Summary);
    }

    private static CombinedAnalysisResult Result()
    {
        var child = new PlanNode { NodeType = "Seq Scan", RelationName = "orders" };
        var planFinding = new PlanAnalysisFinding(child) { PlanIndex = 1, RuleId = "SEQ_SCAN", Title = "Sorok vizsgálata" };
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, new PlanNode { NodeType = "Sort", Children = [child] })),
            [new() { StatementIndex = 1, RuleId = "SELECT_STAR", Title = "Minden oszlop" }], [planFinding]);
        result.CombinedFindings.Add(new()
        {
            RuleId = "LINKED",
            Title = "Összekapcsolt",
            Description = "Leírás",
            Recommendation = "Javaslat",
            SqlObservation = "SQL megfigyelés",
            PlanObservation = "Terv megfigyelés",
            RelatedPlanFinding = planFinding
        });
        return result;
    }
}
