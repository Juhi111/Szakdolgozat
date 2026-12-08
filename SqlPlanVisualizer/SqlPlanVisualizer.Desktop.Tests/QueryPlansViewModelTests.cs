using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class QueryPlansViewModelTests
{
    [Fact]
    public void LiveInvalidationPreservesOfflineAndHistoryButClearsLivePlans()
    {
        var vm = new QueryPlansViewModel();
        var result = Result();
        vm.ShowOffline(result);
        vm.ClearLive();
        Assert.Same(result, vm.Original);
        Assert.True(vm.IsOfflineFile);
        vm.ShowHistory(result);
        vm.ClearOffline();
        vm.ClearLive();
        Assert.Same(result, vm.Original);
        Assert.True(vm.IsHistory);
        vm.ShowAnalysis(result);
        vm.ClearLive();
        Assert.False(vm.HasPlan);
    }

    [Fact]
    public void FocusUsesExactNodeAndPlanIdentityEvenForMatchingOperatorNames()
    {
        var vm = new QueryPlansViewModel();
        var result = Result();
        vm.ShowAnalysis(result);
        Assert.False(vm.FocusNode(Result(), result.Pair.Plan.Root));
        Assert.False(vm.FocusNode(result, new PlanNode { NodeType = "Sort" }));
        Assert.True(vm.FocusNode(result, result.Pair.Plan.Root.Children[0]));
        Assert.Same(result.Pair.Plan.Root.Children[0], vm.SelectedNode);
        vm.Clear();
        Assert.Null(vm.SelectedNode);
        Assert.False(vm.FocusNode(result, result.Pair.Plan.Root));
    }

    [Fact]
    public void ReplacingOfflineWithLivePreventsOldFileInvalidationFromClearingLiveDisplay()
    {
        var vm = new QueryPlansViewModel();
        vm.ShowOffline(Result());
        var live = Result();
        vm.ShowAnalysis(live);
        vm.ClearOffline();
        Assert.Same(live, vm.Original);
        Assert.False(vm.IsOffline);
        Assert.True(vm.HasSinglePlan);
    }

    private static CombinedAnalysisResult Result() => new(new(new() { StatementIndex = 1 }, new(1,
        new PlanNode { NodeType = "Sort", Children = [new() { NodeType = "Seq Scan" }] })), [], []);
}
