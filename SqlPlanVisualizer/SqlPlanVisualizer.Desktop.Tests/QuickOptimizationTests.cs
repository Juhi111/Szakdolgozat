using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views.OptimizationPreview;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class QuickOptimizationTests
{
    private const string SingletonSql = "SELECT customer_id FROM orders WHERE customer_id IN (42);";

    [Fact]
    public async Task CompletedAnalysisNotifiesBindingsAndOpensResults()
    {
        var vm = CreateViewModel();
        vm.SqlText = SingletonSql;
        bool publishedSuggestions = false;
        bool publishedVisibility = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.RewriteSuggestions) && vm.RewriteSuggestions.Count > 0)
                publishedSuggestions = true;
            if (e.PropertyName == nameof(vm.HasRewriteSuggestions) && vm.HasRewriteSuggestions)
                publishedVisibility = true;
        };

        await ExecuteAsync(vm.OptimizeCommand);

        var suggestion = Assert.Single(vm.RewriteSuggestions);
        Assert.Contains("customer_id = 42", suggestion.SuggestedSql);
        Assert.True(publishedSuggestions);
        Assert.True(publishedVisibility);
        Assert.Equal(1, vm.SelectedTabIndex);
        Assert.Contains("Eredményellenőrzés és mérés még nem történt", vm.StatusMessage);
    }

    [Theory]
    [InlineData("SELECT 1;", "nem készült átírási javaslat", 1)]
    [InlineData("SELECT FROM;", "nem dolgozható fel", 0)]
    [InlineData("SELECT 1; SELECT 2;", "egyetlen SQL-utasítást", 0)]
    [InlineData("UPDATE orders SET customer_id = 42;", "SELECT lekérdezésekhez", 0)]
    [InlineData("", "Először adj meg", 0)]
    public async Task EditedSqlClearsPreviousCardsAndReportsCurrentOutcome(string sql, string message, int tab)
    {
        var vm = CreateViewModel();
        vm.SqlText = SingletonSql;
        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Single(vm.RewriteSuggestions);

        vm.SqlText = sql;
        Assert.False(vm.HasRewriteSuggestions);
        Assert.Empty(vm.RewriteSuggestions);
        Assert.Equal(0, vm.SelectedTabIndex);
        Assert.DoesNotContain("Az elemzés elkészült", vm.StatusMessage);

        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Empty(vm.RewriteSuggestions);
        Assert.False(vm.HasRewriteSuggestions);
        Assert.Equal(tab, vm.SelectedTabIndex);
        Assert.Contains(message, vm.StatusMessage);
    }

    [Fact]
    public async Task SqlChangedDuringAnalysisDoesNotPublishOldResultsOrSwitchTabs()
    {
        var workflow = new DeferredWorkflow(CreateWorkflow());
        var vm = CreateViewModel(workflow);
        vm.SqlText = SingletonSql;
        Task completion = ExecuteAsync(vm.OptimizeCommand);
        vm.SqlText = "SELECT 1;";
        workflow.Continue.SetResult();

        await completion;

        Assert.Empty(vm.RewriteSuggestions);
        Assert.False(vm.HasRewriteSuggestions);
        Assert.Equal(0, vm.SelectedTabIndex);
        Assert.Contains("közben megváltozott", vm.StatusMessage);
    }

    [Fact]
    public Task WindowRendersRealSuggestionsAndInvalidatesThemWhenEditorChanges() => OnStaAsync(async () =>
    {
        var vm = CreateViewModel();
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            var tabs = (TabControl)window.FindName("ScreenTabs");
            var suggestions = (ItemsControl)window.FindName("RewriteSuggestionsList");
            var results = (StackPanel)window.FindName("SuggestionResults");
            var status = (TextBlock)window.FindName("ResultStatus");

            // Open the result tab first so the bindings already hold the initial empty list.
            tabs.SelectedIndex = 1;
            Layout(window);
            Assert.Empty(suggestions.Items);
            Assert.Equal(Visibility.Collapsed, results.Visibility);
            Assert.Contains("Még nincs elemzési eredmény", status.Text);

            vm.SqlText = SingletonSql;
            Layout(window);
            await ExecuteAsync(vm.OptimizeCommand);
            Layout(window);

            var suggestion = Assert.Single(vm.RewriteSuggestions);
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.Equal(Visibility.Visible, results.Visibility);
            Assert.Same(suggestion, Assert.Single(suggestions.Items.Cast<SqlRewriteSuggestion>()));
            Assert.Contains(Descendants(suggestions).OfType<TextBox>(), t => t.IsReadOnly && t.Text == suggestion.SuggestedSql);
            Assert.Contains(Descendants(suggestions).OfType<TextBlock>(), t => t.Text == suggestion.Explanation);
            Assert.Contains(Descendants(suggestions).OfType<TextBlock>(), t => t.Text == suggestion.Preconditions);
            Assert.Equal(vm.StatusMessage, status.Text);
            Assert.DoesNotContain(Descendants((DependencyObject)window.Content).OfType<TextBlock>(), t => t.Text is "840 ms" or "12 ms" or "98,6%");

            tabs.SelectedIndex = 0;
            Layout(window);
            var editor = Descendants((DependencyObject)window.Content).OfType<TextBox>().Single(t => !t.IsReadOnly);
            editor.Text = "SELECT 1;";
            Assert.Equal("SELECT 1;", vm.SqlText);
            Assert.Empty(vm.RewriteSuggestions);

            tabs.SelectedIndex = 1;
            Layout(window);
            Assert.Empty(suggestions.Items);
            Assert.Equal(Visibility.Collapsed, results.Visibility);
            Assert.Contains("SQL megváltozott", status.Text);
            await ExecuteAsync(vm.OptimizeCommand);
            Layout(window);
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.Contains("nem készült átírási javaslat", status.Text);
            Assert.Empty(suggestions.Items);
        }
        finally { window.Close(); }
    });

    private static QuickOptimizationViewModel CreateViewModel(IAnalysisWorkflowService? workflow = null)
    {
        var session = new DatabaseSession();
        session.Set(new DatabaseConnectionOptions { Database = "test", Username = "tester" }, "test-only-password");
        return new QuickOptimizationViewModel(new FileDialogService(), new TextFileReader(), session,
            workflow ?? CreateWorkflow(), new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()));
    }

    private static IAnalysisWorkflowService CreateWorkflow() => MainViewModelDependencies.Create(AppSettingsLoader.Load()).Workflow;

    private static Task ExecuteAsync(ICommand command)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            if (!command.CanExecute(null))
                return;
            command.CanExecuteChanged -= handler;
            completion.TrySetResult();
        };
        command.CanExecuteChanged += handler;
        command.Execute(null);
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private static Task OnStaAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await action(); completion.TrySetResult(); }
                catch (Exception ex) { completion.TrySetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }

    private static void Layout(Window window)
    {
        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(1180, 780));
        root.Arrange(new Rect(0, 0, 1180, 780));
        root.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        root.UpdateLayout();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private sealed class DeferredWorkflow(IAnalysisWorkflowService inner) : IAnalysisWorkflowService
    {
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default)
        {
            await Continue.Task;
            return await inner.AnalyzeSqlAsync(sql, token);
        }
        public SqlParseSummary ParseSql(string sql) => inner.ParseSql(sql);
        public Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default) => throw new NotSupportedException();
        public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null) => throw new NotSupportedException();
        public CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings) => throw new NotSupportedException();
        public Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default) => throw new NotSupportedException();
        public IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result) => throw new NotSupportedException();
    }
}
