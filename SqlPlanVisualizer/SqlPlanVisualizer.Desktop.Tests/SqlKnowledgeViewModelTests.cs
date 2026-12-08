using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public class SqlKnowledgeViewModelTests
{
    [Fact]
    public void LinkedConceptNavigationClearsFiltersAndReturnsToRewrite()
    {
        var vm = new SqlKnowledgeViewModel { Category = SqlKnowledgeCatalog.Rewrites, Search = "date_cast_range" };
        Assert.Single(vm.Articles);
        Assert.True(vm.OpenRule("DATE_CAST_RANGE_REWRITE"));
        var rewrite = vm.SelectedArticle;
        Assert.True(vm.OpenArticle("btree"));
        Assert.Equal("btree", vm.SelectedArticle!.Id);
        Assert.Equal("", vm.Search);
        Assert.Equal("Minden téma", vm.Category);
        Assert.True(vm.CanGoBack);
        vm.Back();
        Assert.Same(rewrite, vm.SelectedArticle);
        Assert.False(vm.OpenRule("UNKNOWN"));
        Assert.Same(rewrite, vm.SelectedArticle);
    }
    [Fact]
    public void FilteringHandlesEmptyResultsAndPreservesCurrentSelectionWhenPossible()
    {
        var vm = new SqlKnowledgeViewModel();
        vm.OpenArticle("index");
        vm.Search = "index";
        Assert.Equal("index", vm.SelectedArticle!.Id);
        vm.Search = "nincsenilyen123";
        Assert.Empty(vm.Articles);
        Assert.Null(vm.SelectedArticle);
        Assert.Contains("Nincs találat", vm.ResultsText);
        vm.Search = "";
        vm.Category = SqlKnowledgeCatalog.Basics;
        Assert.All(vm.Articles, a => Assert.Equal(SqlKnowledgeCatalog.Basics, a.Category));
    }
}
