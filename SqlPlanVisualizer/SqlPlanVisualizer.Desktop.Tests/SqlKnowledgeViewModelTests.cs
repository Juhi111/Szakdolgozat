using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public class SqlKnowledgeViewModelTests
{
    [Fact]
    public void ArticlesWithoutRulesReturnWhenRuleFiltersAreCleared()
    {
        var vm = new SqlKnowledgeViewModel { Category = SqlKnowledgeCatalog.Basics };
        var basics = vm.Articles.ToArray();
        Assert.NotEmpty(basics);
        Assert.All(basics, article => Assert.Empty(article.RuleClassifications));
        vm.OfflineRewritesOnly = true;
        Assert.Empty(vm.Articles);
        vm.OfflineRewritesOnly = false;
        Assert.Equal(basics, vm.Articles);
        vm.RuleFamily = RuleCatalog.FamilyName(RuleFamily.Aggregation);
        Assert.Empty(vm.Articles);
        vm.RuleFamily = SqlKnowledgeViewModel.AllFamilies;
        Assert.Equal(basics, vm.Articles);
        vm.RuleApplication = RuleCatalog.ApplicationName(RuleApplication.Diagnostic);
        Assert.Empty(vm.Articles);
        vm.RuleApplication = SqlKnowledgeViewModel.AllApplications;
        Assert.Equal(basics, vm.Articles);
    }

    [Fact]
    public void TopicGroupsHaveStableOrderAndAlphabeticalTitlesWithinEachGroup()
    {
        var vm = new SqlKnowledgeViewModel();
        Assert.Equal(new[] { "Minden téma" }.Concat(SqlKnowledgeCatalog.Categories), vm.Categories);
        Assert.Equal(SqlKnowledgeCatalog.Categories, vm.Articles.Select(a => a.Category).Distinct());
        var comparer = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("hu-HU"), false);
        foreach (var category in SqlKnowledgeCatalog.Categories)
        {
            var titles = vm.Articles.Where(a => a.Category == category).Select(a => a.Title).ToArray();
            Assert.NotEmpty(titles);
            Assert.Equal(titles.OrderBy(title => title, comparer), titles);
            vm.Category = category;
            Assert.All(vm.Articles, a => Assert.Equal(category, a.Category));
            Assert.NotNull(vm.SelectedArticle);
            vm.Category = "Minden téma";
        }
    }

    [Fact]
    public void RuleLinkOpensItsTopicFromAnotherGroupAndBackRestoresTheArticle()
    {
        var vm = new SqlKnowledgeViewModel { Category = SqlKnowledgeCatalog.ExplainObservations };
        var observation = vm.SelectedArticle;
        Assert.NotNull(observation);
        Assert.True(vm.OpenRule("DATE_CAST_RANGE_REWRITE"));
        Assert.Equal(SqlKnowledgeCatalog.Rewrites, vm.SelectedArticle!.Category);
        Assert.Contains(vm.SelectedArticle, vm.Articles);
        Assert.NotEmpty(vm.SelectedArticle.Sections);
        vm.Back();
        Assert.Same(observation, vm.SelectedArticle);
        Assert.Contains(observation, vm.Articles);
    }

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

    [Fact]
    public void RuleFiltersCombineAndOfflineDoesNotOfferMetadataOnlyOrExperimentalRules()
    {
        var vm = new SqlKnowledgeViewModel { Category = SqlKnowledgeCatalog.Rewrites };
        vm.RuleFamily = RuleCatalog.FamilyName(RuleFamily.Subqueries);
        vm.RuleApplication = RuleCatalog.ApplicationName(RuleApplication.Conditional);
        Assert.Equal("NOT_IN_EXISTS_REWRITE", Assert.Single(Assert.Single(vm.Articles).RuleIds));
        vm.OfflineRewritesOnly = true;
        Assert.Empty(vm.Articles);
        vm.RuleApplication = SqlKnowledgeViewModel.AllApplications;
        Assert.Equal(new[] { "COUNT_EXISTENCE_REWRITE", "EXISTS_SIMPLIFICATION_REWRITE" }, vm.Articles.SelectMany(a => a.RuleIds).Order());

        vm.RuleFamily = SqlKnowledgeViewModel.AllFamilies;
        Assert.Contains(vm.Articles, a => a.RuleIds.Contains("DATE_CAST_RANGE_REWRITE"));
        Assert.Contains(vm.Articles, a => a.RuleIds.Contains("DISTINCT_ROW_NUMBER_REWRITE"));
        Assert.DoesNotContain(vm.Articles, a => a.RuleIds.Contains("EXPERIMENTAL_COLUMNS_REWRITE"));
        Assert.All(vm.Articles, a => Assert.Contains(a.RuleClassifications, r => r.CanSuggestOffline));
        Assert.True(vm.OpenRule("NOT_IN_EXISTS_REWRITE"));
        Assert.False(vm.OfflineRewritesOnly);
        Assert.Equal(SqlKnowledgeViewModel.AllFamilies, vm.RuleFamily);
        Assert.Contains("metaadat", vm.SelectedArticle!.RuleOfflineSummary);
    }

    [Fact]
    public void DiagnosticGroupFilterKeepsObservationsSeparateFromRewrites()
    {
        var vm = new SqlKnowledgeViewModel
        {
            RuleFamily = RuleCatalog.FamilyName(RuleFamily.Aggregation),
            RuleApplication = RuleCatalog.ApplicationName(RuleApplication.Diagnostic)
        };
        Assert.NotEmpty(vm.Articles);
        Assert.Contains(vm.Articles, a => a.RuleIds.Contains("COUNT_CASE_NON_NULL"));
        Assert.Contains(vm.Articles, a => a.RuleIds.Contains("UNORDERED_AGGREGATE"));
        Assert.All(vm.Articles, a => Assert.Contains(a.RuleClassifications, r => r.Family == RuleFamily.Aggregation && r.Application == RuleApplication.Diagnostic));
        Assert.DoesNotContain(vm.Articles, a => a.RuleIds.Contains("HAVING_GROUP_KEY_REWRITE"));
    }
}
