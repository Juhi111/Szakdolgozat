using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

public sealed class PreviewCardInteractionTests
{
    [Fact]
    public Task ChangedRuleLinksAppearOnceWhileKeepingTheOccurrenceCount() => OnStaAsync(async () =>
    {
        using var fixture = await Fixture.CreateAsync();
        fixture.Vm.SqlText = "SELECT id FROM orders WHERE customer_id IN (42) AND order_id IN (17);";
        await ExecuteAsync(fixture.Vm.OptimizeCommand);
        var card = Assert.Single(fixture.Vm.SuggestionCards);
        Assert.Equal(2, card.Suggestion.AppliedSteps.Count);
        var window = new OptimizationPreviewWindow { DataContext = fixture.Vm };
        try
        {
            fixture.Vm.SelectedScreen = Screen.Suggestions;
            Layout(window);
            var suggestions = (ItemsControl)window.FindName("SuggestedSqlList");
            var links = Named<ItemsControl>(FindCard(suggestions, card), "SuggestedChangeLinks");
            var explanation = Assert.IsType<SqlRewriteExplanation>(Assert.Single(links.Items.Cast<object>()));
            Assert.Equal("SINGLETON_IN_REWRITE", explanation.RuleId);
            Assert.Equal(2, explanation.OccurrenceCount);
            var link = Assert.Single(Descendants(links).OfType<Button>());
            Assert.Equal(explanation.DisplayTitle, link.Content);
            Assert.Equal(explanation.RuleId, link.Tag);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task OnlyFasterSuggestedMeasurementCellsAreGreen() => OnStaAsync(async () =>
    {
        using var fixture = await Fixture.CreateAsync();
        fixture.Measurement.Samples = [new(1, true, 10, 4), new(2, false, 10, 10), new(3, true, 10, 12)];
        await CreateOptionalCardAsync(fixture.Vm);
        var card = fixture.Vm.SuggestionCards[0];
        await ExecuteAsync(card.MeasureCommand);
        var window = new OptimizationPreviewWindow { DataContext = fixture.Vm };
        try
        {
            fixture.Vm.SelectedScreen = Screen.Details;
            Layout(window);
            var details = (ItemsControl)window.FindName("SuggestionDetailsList");
            var expander = Descendants(details).OfType<Expander>().Single(item => ReferenceEquals(item.DataContext, card) && Equals(item.Header, "Mérési adatok"));
            expander.IsExpanded = true;
            Layout(window);
            var grid = Named<DataGrid>(expander, "MeasurementSamples");
            Assert.Equal(3, grid.Items.Count);
            foreach (var item in grid.Items.Cast<QuickOptimizationSuggestionViewModel.MeasurementSample>())
            {
                grid.ScrollIntoView(item, grid.Columns[2]);
                Layout(window);
                DependencyObject? ancestor = grid.Columns[2].GetCellContent(item);
                while (ancestor is not null && ancestor is not DataGridCell)
                    ancestor = VisualTreeHelper.GetParent(ancestor);
                var cell = Assert.IsType<DataGridCell>(ancestor);
                Assert.Same(grid.Columns[2], cell.Column);
                Assert.Equal(item.IsSuggestedFaster, cell.Background?.ToString() == "#FFD8EEDF");
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task EachSuggestedSqlCardHasItsOwnDownloadAction() => OnStaAsync(async () =>
    {
        using var fixture = await Fixture.CreateAsync();
        await CreateOptionalCardAsync(fixture.Vm);
        var window = new OptimizationPreviewWindow { DataContext = fixture.Vm };
        try
        {
            fixture.Vm.SelectedScreen = Screen.Suggestions;
            Layout(window);
            var suggestions = (ItemsControl)window.FindName("SuggestedSqlList");
            Assert.Equal(2, fixture.Vm.SuggestionCards.Count);
            foreach (var suggestion in fixture.Vm.SuggestionCards)
            {
                var button = Named<Button>(FindCard(suggestions, suggestion), "DownloadSuggestedSqlButton");
                Assert.Same(suggestion.SaveSqlCommand, button.Command);
                Assert.True(button.IsEnabled);
            }
            Assert.Equal(0, fixture.Measurement.Calls);
            SaveSnapshot(window, "suggested-sql-download");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task OptionalMeasurementHighlightsItsNextStepAndResultLinkFindsTheMatchingSql() => OnStaAsync(async () =>
    {
        using var fixture = await Fixture.CreateAsync();
        var vm = fixture.Vm;
        await CreateOptionalCardAsync(vm);
        var optional = vm.SuggestionCards[1];
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            Layout(window);
            var suggestions = (ItemsControl)window.FindName("SuggestedSqlList");
            var card = FindCard(suggestions, optional);
            var beforeFeedback = Named<Border>(card, "MeasurementFeedback").Background?.ToString();
            var beforeButton = Named<Button>(card, "ShowMeasuredResultsButton").Background.ToString();

            await ExecuteAsync(optional.MeasureCommand);
            Assert.Equal(Screen.Results, vm.SelectedScreen);
            Assert.Equal(1, fixture.Measurement.Calls);
            Assert.True(optional.HasMeasurement);
            vm.SelectedScreen = Screen.Suggestions;
            Layout(window);
            card = FindCard(suggestions, optional);
            var feedback = Named<Border>(card, "MeasurementFeedback");
            var resultsButton = Named<Button>(card, "ShowMeasuredResultsButton");
            Assert.NotEqual(beforeFeedback, feedback.Background.ToString());
            Assert.NotEqual(beforeButton, resultsButton.Background.ToString());
            Assert.True(resultsButton.IsEnabled);
            Assert.Contains(Descendants(feedback).OfType<TextBlock>(), text => text.Text == optional.MeasurementStatus);
            feedback.BringIntoView();
            Layout(window);
            SaveSnapshot(window, "optional-measurement-next-step");

            resultsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Assert.Equal(Screen.Results, vm.SelectedScreen);
            var results = (ItemsControl)window.FindName("RewriteSuggestionsList");
            var showSql = Descendants(results).OfType<Button>().Single(button => ReferenceEquals(button.DataContext, optional) && Equals(button.Content, "Javasolt SQL"));
            showSql.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Assert.Equal(Screen.Suggestions, vm.SelectedScreen);
            var scroll = (ScrollViewer)window.FindName("SuggestedSqlScroll");
            card = FindCard(suggestions, optional);
            double top = card.TransformToAncestor(scroll).Transform(new Point()).Y;
            Assert.True(scroll.VerticalOffset > 100, $"The optional card should scroll past the first suggestion; offset: {scroll.VerticalOffset}.");
            Assert.InRange(top, -2, scroll.ViewportHeight - 40);
            Assert.Equal(1, fixture.Measurement.Calls);
            SaveSnapshot(window, "matching-suggested-sql-navigation");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task DeferredSqlCardNavigationDoesNotBringBackTheTabAfterTheUserLeavesIt() => OnStaAsync(async () =>
    {
        using var fixture = await Fixture.CreateAsync();
        await CreateOptionalCardAsync(fixture.Vm);
        fixture.Vm.SelectedScreen = Screen.Results;
        var window = new OptimizationPreviewWindow { DataContext = fixture.Vm };
        try
        {
            Layout(window);
            var results = (ItemsControl)window.FindName("RewriteSuggestionsList");
            var showSql = Descendants(results).OfType<Button>().Single(button => ReferenceEquals(button.DataContext, fixture.Vm.SuggestionCards[1]) && Equals(button.Content, "Javasolt SQL"));
            showSql.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            fixture.Vm.SelectedScreen = Screen.Details;
            Layout(window);
            Assert.Equal(Screen.Details, fixture.Vm.SelectedScreen);
            Assert.Equal(0, fixture.Measurement.Calls);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task RoutineTabDisablesSqlActionsAndOpensTheSharedWorkspaceForMissingParameters() => OnStaAsync(async () =>
    {
        using var fixture = await Fixture.CreateAsync();
        var vm = fixture.Vm;
        vm.SqlText = "SELECT 1;";
        vm.RoutineBrowser.NameFilter = "routine";
        await vm.RoutineBrowser.SearchAsync();
        vm.RoutineBrowser.SelectedRoutine = Assert.Single(vm.RoutineBrowser.Routines);
        Assert.True(vm.RoutineBrowser.CanPrepareAnalysis);
        vm.InputSourceTabIndex = 2;
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            Layout(window);
            var input = (FrameworkElement)window.FindName("QuickInputPanel");
            var primarySql = (Button)window.FindName("OptimizeAndCompareButton");
            var sqlOnly = Descendants(input).OfType<Button>().Single(button => Equals(button.Content, "Csak SQL-javaslatok"));
            var fetchPlan = Descendants(input).OfType<Button>().Single(button => Equals(button.Content, "Terv lekérése"));
            Assert.False(primarySql.IsEnabled);
            Assert.False(sqlOnly.IsEnabled);
            Assert.False(fetchPlan.IsEnabled);
            var routineTab = (TabItem)window.FindName("RoutineSearchTab");
            Assert.Equal(2, Descendants((DependencyObject)routineTab.Content).OfType<TextBox>().Count(box => !box.IsReadOnly));
            SaveSnapshot(window, "routine-browser-without-duplicate-parameters");
            var routine = (Button)window.FindName("UseSelectedRoutineButton");
            Assert.True(routine.IsEnabled);
            Assert.Same(vm.OptimizeSelectedRoutineCommand, routine.Command);
            await ExecuteAsync(routine.Command);
            Layout(window);
            Assert.Equal(2, vm.InputSourceTabIndex);
            Assert.Equal(Screen.Routines, vm.SelectedScreen);
            var item = Assert.Single(vm.RoutineBatch.Items);
            Assert.False(item.CanTest);
            Assert.Null(item.Report);
            Assert.Equal("", Assert.Single(Assert.Single(item.Cases).Parameters).SqlValue);
            var statusBanner = (Border)window.FindName("WorkspaceStatusBanner");
            Assert.Equal(Visibility.Collapsed, statusBanner.Visibility);
            var workspace = Assert.IsAssignableFrom<FrameworkElement>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            Assert.Equal(vm.RoutineBatch.Status, Named<TextBlock>(workspace, "RoutineWorkspaceStatus").Text);
            Assert.Contains(Descendants(workspace).OfType<TextBlock>(), text => text.Text == item.TestReadiness && text.Visibility == Visibility.Visible);
            Assert.Empty(vm.SuggestionCards);
            Assert.Equal(0, fixture.Measurement.Calls);
            SaveSnapshot(window, "routine-missing-parameter-feedback");
            vm.SelectedScreen = Screen.Input;
            vm.InputSourceTabIndex = 0;
            Layout(window);
            Assert.True(primarySql.IsEnabled);
            Assert.True(sqlOnly.IsEnabled);
            Assert.True(fetchPlan.IsEnabled);
        }
        finally { window.Close(); }
    });

    private static async Task CreateOptionalCardAsync(QuickOptimizationViewModel vm)
    {
        vm.SqlText = "SELECT name FROM customers WHERE customer_id IN (42) AND lower(name) = 'adam';";
        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Single(vm.SuggestionCards);
        vm.Experimental!.Options.Single(option => option.Key == "case").IsSelected = true;
        vm.Experimental.Create();
        Assert.Equal(2, vm.SuggestionCards.Count);
        Assert.True(vm.SuggestionCards[1].Suggestion.IsExperimental);
    }

    private static Border FindCard(ItemsControl list, QuickOptimizationSuggestionViewModel card) =>
        Descendants(list).OfType<Border>().Single(border => border.Name == "SuggestedSqlCard" && ReferenceEquals(border.DataContext, card));

    private sealed class Fixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "preview-card-interaction", Guid.NewGuid().ToString("N"));
        public Measurement Measurement { get; } = new();
        public QuickOptimizationViewModel Vm { get; private set; } = null!;
        public static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture();
            var settings = new UserSettingsService(Path.Combine(fixture._directory, "settings.json"));
            await settings.SaveAsync(new() { SaveAnalysisHistory = false, HistoryDirectory = Path.Combine(fixture._directory, "history") });
            var session = new DatabaseSession();
            session.Set(new() { Database = "test", Username = "tester" }, "");
            fixture.Vm = new(new FileDialogService(), new TextFileReader(), session, AnalysisServiceFactory.Create(AppSettingsLoader.Load()).Workflow,
                new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), fixture.Measurement, routineCatalog: new RoutineCatalog(), history: new QuickHistoryViewModel(settings), routineOptimization: new RoutineWorkflowFake());
            return fixture;
        }
        public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
    }

    private sealed class RoutineCatalog : IRoutineCatalogService
    {
        public Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<DatabaseRoutine>>([new(1, "public", "daily_orders", "f", "p_day date")]);
        public Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default) =>
            Task.FromResult<string?>("CREATE FUNCTION public.daily_orders(p_day date) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.customer_id FROM public.orders o WHERE o.ordered_at::date = p_day AND o.status IN ('paid', 'paid') $$");
    }

    private sealed class Measurement : IQuickOptimizationMeasurementService
    {
        public int Calls;
        public IReadOnlyList<BenchmarkSample> Samples = [new(1, true, 10, 4), new(2, false, 11, 5), new(3, true, 12, 6)];
        public Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password, int measurementPairs,
            IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            var plan = new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan", RelationName = "customers" });
            var original = new CombinedAnalysisResult(new(new SqlStatementSummary { StatementIndex = 1, StatementType = "SELECT" }, plan), [], []);
            return Task.FromResult(new SqlRewriteComparison(original, suggestion, plan, [], [], new() { StatementIndex = 1 })
            {
                Execution = new(new(ResultCheckStatus.MatchingRows, "", 1, 1), new QueryBenchmark(Samples), "", "", DateTimeOffset.UtcNow)
            });
        }
    }

}
