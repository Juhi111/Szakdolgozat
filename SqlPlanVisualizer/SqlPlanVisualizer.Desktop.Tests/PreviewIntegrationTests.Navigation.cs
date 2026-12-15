using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class PreviewNavigationTests
{
    [Fact]
    public void KnowledgeLinkReturnsToItsSourcePageWithoutExecutingAnything()
    {
        var vm = Create();
        vm.SqlText = "SELECT customer_id FROM orders;";
        vm.SelectedTabIndex = 3;
        vm.NavigationRequested += target => { if (target == "knowledge") vm.SelectedTabIndex = 5; };
        vm.OpenKnowledge("DATE_CAST_RANGE_REWRITE");
        Assert.Equal(5, vm.SelectedTabIndex);
        Assert.True(vm.BackCommand.CanExecute(null));
        Assert.Equal("Vissza: Javasolt SQL", vm.BackToolTip);
        vm.BackCommand.Execute(null);
        Assert.Equal(3, vm.SelectedTabIndex);
        Assert.Equal("SELECT customer_id FROM orders;", vm.SqlText);
        Assert.False(vm.IsRunningWorkflow);
        Assert.False(vm.IsFetchingPlan);
    }

    [Fact]
    public void RepeatedBackPopsPagesWithoutMakingNavigationLoops()
    {
        var vm = Create();
        Assert.False(vm.CanGoBack);
        Assert.False(vm.BackCommand.CanExecute(null));
        vm.SelectedTabIndex = 1;
        vm.SelectedTabIndex = 1;
        vm.SelectedTabIndex = 3;
        vm.SelectedTabIndex = 5;
        vm.SelectedTabIndex = 2;
        foreach (int expected in new[] { 5, 3, 1, 0 })
        {
            vm.BackCommand.Execute(null);
            Assert.Equal(expected, vm.SelectedTabIndex);
        }
        Assert.False(vm.CanGoBack);
        Assert.False(vm.BackCommand.CanExecute(null));
        vm.BackCommand.Execute(null);
        Assert.Equal(0, vm.SelectedTabIndex);
    }

    [Fact]
    public void ReturningToKnowledgeRestoresArticleAndFilters()
    {
        var vm = Create();
        vm.SelectedTabIndex = 5;
        vm.Knowledge.OpenRule("DATE_CAST_RANGE_REWRITE");
        vm.Knowledge.Search = "date_cast_range";
        vm.Knowledge.Category = SqlKnowledgeCatalog.Rewrites;
        vm.Knowledge.RuleFamily = RuleCatalog.FamilyName(RuleFamily.Predicates);
        vm.Knowledge.RuleApplication = RuleCatalog.ApplicationName(RuleApplication.Conditional);
        vm.Knowledge.OfflineRewritesOnly = true;
        string article = vm.Knowledge.SelectedArticle!.Id;
        vm.SelectedTabIndex = 2;
        vm.Knowledge.OpenArticle("btree");
        vm.BackCommand.Execute(null);
        Assert.Equal(5, vm.SelectedTabIndex);
        Assert.Equal(article, vm.Knowledge.SelectedArticle!.Id);
        Assert.Equal("date_cast_range", vm.Knowledge.Search);
        Assert.Equal(SqlKnowledgeCatalog.Rewrites, vm.Knowledge.Category);
        Assert.Equal(RuleCatalog.FamilyName(RuleFamily.Predicates), vm.Knowledge.RuleFamily);
        Assert.Equal(RuleCatalog.ApplicationName(RuleApplication.Conditional), vm.Knowledge.RuleApplication);
        Assert.True(vm.Knowledge.OfflineRewritesOnly);
        Assert.Single(vm.Knowledge.Articles);
    }

    [Fact]
    public void ReturningToInputRestoresTheRoutineOrFileSubview()
    {
        var vm = Create();
        vm.InputSourceTabIndex = 2;
        vm.SelectedTabIndex = 3;
        vm.InputSourceTabIndex = 0;
        vm.BackCommand.Execute(null);
        Assert.Equal(0, vm.SelectedTabIndex);
        Assert.Equal(2, vm.InputSourceTabIndex);
    }

    [Fact]
    public void ClearWorkspaceResetsBackNavigationAndNotifiesAvailability()
    {
        var vm = Create();
        int commandChanges = 0;
        vm.BackCommand.CanExecuteChanged += (_, _) => commandChanges++;
        vm.SelectedTabIndex = 3;
        vm.SelectedTabIndex = 5;
        Assert.True(vm.CanGoBack);
        vm.ClearWorkspace();
        Assert.Equal(0, vm.SelectedTabIndex);
        Assert.False(vm.CanGoBack);
        Assert.False(vm.BackCommand.CanExecute(null));
        Assert.True(commandChanges >= 2);
    }

    private static QuickOptimizationViewModel Create() => new(new FileDialogService(), new NoFileRead(), new DatabaseSession(), new NoWorkflow(), new SqlRewriteService([]));
    private sealed class NoFileRead : ITextFileReader
    {
        public Task<string> ReadAsync(string path) => throw new InvalidOperationException("Navigation must not read SQL files.");
    }
    private sealed class NoWorkflow : IAnalysisWorkflowService
    {
        private static InvalidOperationException Unexpected() => new("Navigation must not start analysis or database work.");
        public SqlParseSummary ParseSql(string sql) => throw Unexpected();
        public Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default) => throw Unexpected();
        public Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default) => throw Unexpected();
        public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null) => throw Unexpected();
        public CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings) => throw Unexpected();
        public Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default) => throw Unexpected();
        public IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result) => throw Unexpected();
    }
}
