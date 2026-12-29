using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using SqlPlanVisualizer.Desktop.Views.OptimizationPreview;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineBatchViewTests
{
    [Fact]
    public Task RescanningHidesSelectedRoutinePanelsAndKeepsCancellationVisible() => OnStaAsync(async () =>
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        await f.Vm.ReviewAsync();
        await f.Vm.SaveSelectedAsync();
        f.Vm.Stage = 1;
        var view = new RoutineBatchView { DataContext = f.Vm };
        var window = new Window { Content = view, Width = 1300, Height = 850 };
        try
        {
            Layout(window);
            Assert.Equal(Visibility.Visible, Named<Border>(view, "RoutineAppliedPanel").Visibility);
            Assert.Equal(Visibility.Visible, Assert.IsType<ScrollViewer>(view.FindName("RoutineSelectedContent")).Visibility);
            f.Catalog.ScanReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var scan = f.Vm.ScanAsync();
            Layout(window);
            Assert.False(f.Vm.HasSelectedItem);
            Assert.Equal(Visibility.Collapsed, Assert.IsType<ScrollViewer>(view.FindName("RoutineSelectedContent")).Visibility);
            var cancel = Named<Button>(view, "RoutineCancelButton");
            Assert.True(cancel.IsEnabled);
            Assert.Equal(Color.FromRgb(242, 171, 85), Assert.IsType<SolidColorBrush>(cancel.Background).Color);
            f.Catalog.ScanReply.SetResult([]);
            await scan;
            Layout(window);
            Assert.False(cancel.IsEnabled);
            Assert.Equal(Visibility.Collapsed, Assert.IsType<ScrollViewer>(view.FindName("RoutineSelectedContent")).Visibility);
            f.Catalog.ScanReply = null;
            await f.PrepareAsync();
            Layout(window);
            Assert.True(f.Vm.HasSelectedItem);
            Assert.Equal(Visibility.Visible, Assert.IsType<ScrollViewer>(view.FindName("RoutineSelectedContent")).Visibility);
            Assert.Equal(Visibility.Collapsed, Named<Border>(view, "RoutineAppliedPanel").Visibility);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task SqlRoutineDefinitionPreviewFormatsHeaderAndQueryWithoutChangingThePlan() => OnStaAsync(async () =>
    {
        const string definition = "CREATE OR REPLACE FUNCTION public.daily_orders(p_day date) RETURNS TABLE(order_id integer, customer_id integer, ordered_at timestamp, amount numeric, status text) LANGUAGE sql STABLE AS $$SELECT o.id, o.customer_id, o.ordered_at, o.amount, o.status FROM public.orders o WHERE o.ordered_at >= p_day AND o.ordered_at < p_day + 1 AND o.status IN ('paid','paid') AND o.amount >= 100 ORDER BY o.ordered_at, o.id$$";
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [new("p_day", "date")];
        await f.Vm.LoadWithValuesAsync(new(new(1, "public", "daily_orders", "f", "p_day date"), definition), ["'2025-01-01'"]);
        var item = Assert.Single(f.Vm.Items);
        string replacement = item.Plan.ReplacementDefinition;
        var window = new OptimizationPreviewWindow();
        try
        {
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedScreen = Screen.Routines;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = f.Vm;
            window.Show();
            var previewWindow = await OpenPreviewAsync(view, window);
            Layout(previewWindow);
            var text = Named<RoutineDefinitionView>(previewWindow, "RoutineReplacementDefinition");
            Assert.True(text.IsReadOnly);
            Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(replacement), text.DisplayText);
            Assert.Contains("\nWHERE", text.DisplayText.Replace("\r\n", "\n", StringComparison.Ordinal));
            Assert.Contains("\nRETURNS TABLE", text.DisplayText.Replace("\r\n", "\n", StringComparison.Ordinal));
            Assert.Equal(replacement, item.Plan.ReplacementDefinition);
            Assert.Equal(definition, item.Plan.Source.Definition);
            var summary = Named<ItemsControl>(previewWindow, "RoutineChangeSummary");
            Assert.Equal(item.ChangeSummary, summary.Items.Cast<SqlRewriteExplanation>());
            Assert.Contains(Descendants(summary).OfType<TextBlock>(), block => block.Text == item.ChangeSummary[0].Change);
            foreach (var block in Descendants(summary).OfType<TextBlock>())
                Assert.True(Contrast(Assert.IsType<SolidColorBrush>(block.Foreground).Color, Color.FromRgb(228, 239, 244)) >= 4.5, block.Text);
            Assert.DoesNotContain(Descendants(view).OfType<Expander>(), expander => Equals(expander.Header, "Eredeti teljes definíció"));
            Assert.Empty(f.Service.Tests);
            Assert.Equal(0, f.Service.ApplyCalls);
            Assert.Null(view.FindName("RoutineReplacementPreviewPanel"));
            Assert.Equal(ResizeMode.CanResize, previewWindow.ResizeMode);
            Assert.Same(window, previewWindow.Owner);
            previewWindow.Width = 900;
            previewWindow.Height = 560;
            await previewWindow.Dispatcher.InvokeAsync(previewWindow.UpdateLayout, DispatcherPriority.ApplicationIdle);
            double previousHeight = text.ActualHeight;
            previewWindow.Width = 1100;
            previewWindow.Height = 700;
            await previewWindow.Dispatcher.InvokeAsync(previewWindow.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Assert.True(text.ActualHeight > previousHeight, $"SQL height: {previousHeight} -> {text.ActualHeight}");
            Assert.Same(previewWindow, await OpenPreviewAsync(view, window));
            SaveSnapshot((FrameworkElement)previewWindow.Content, "routine-definition-window");
            Descendants(previewWindow).OfType<Button>().Single(button => Equals(button.Content, "Bezárás")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(window.OwnedWindows.Cast<Window>());
            var reopened = await OpenPreviewAsync(view, window);
            Assert.NotSame(previewWindow, reopened);
            reopened.Close();
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ThreeStagesKeepCatalogSearchSeparateFromPreparationAndMeasurement() => OnStaAsync(async () =>
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = [f.Catalog.Source, RoutineWorkflowFake.Source(2, "second")];
        var view = new RoutineBatchView { DataContext = f.Vm };
        var window = new Window { Content = view };
        try
        {
            Layout(window);
            Assert.Equal(0, f.Vm.Stage);
            Assert.Null(view.FindName("RoutineSuggestAllTestCasesButton"));
            await f.Vm.ScanAsync(); Layout(window);
            Assert.Equal(2, Named<ListBox>(view, "RoutineCandidates").Items.Count);
            Assert.Empty(f.Service.Prepared);
            SaveSnapshot((FrameworkElement)window.Content, "routine-three-step-selection");
            f.Vm.Candidates[1].IsSelected = true;
            await RoutineWorkflowFake.ExecuteAsync(Named<Button>(view, "RoutinePrepareSelectedButton").Command);
            Layout(window);
            Assert.Equal(1, f.Vm.Stage);
            Assert.Single(f.Vm.Items);
            Assert.Empty(f.Service.Tests);
            SaveSnapshot((FrameworkElement)window.Content, "routine-three-step-review");
            await RoutineWorkflowFake.ExecuteAsync(Named<Button>(view, "RoutineReviewButton").Command);
            Layout(window);
            Assert.Equal(2, f.Vm.Stage);
            Assert.Single(f.Service.Tests);
            Assert.True(Named<Button>(view, "RoutineSaveSelectedButton").IsEnabled);
            Assert.Equal(0, f.Service.ApplyCalls);
            SaveSnapshot((FrameworkElement)window.Content, "routine-three-step-summary");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task BulkSaveButtonBecomesAvailableOnlyAfterSuccessfulMeasurement() => OnStaAsync(async () =>
    {
        var f = new RoutineWorkspaceFixture();
        var view = new RoutineBatchView { DataContext = f.Vm };
        var window = new Window { Content = view };
        try
        {
            Layout(window);
            var button = Assert.IsType<Button>(view.FindName("RoutineSaveSelectedButton"));
            Assert.Same(f.Vm.SaveSelectedCommand, button.Command);
            Assert.False(button.IsEnabled);
            await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
            Layout(window);
            Assert.False(button.IsEnabled);
            Assert.Equal(Visibility.Collapsed, Named<TextBlock>(view, "RoutineTestReadiness").Visibility);

            var item = Assert.Single(f.Vm.Items);
            await f.Vm.TestItemAsync(item);
            Layout(window);
            Assert.True(button.IsEnabled);

            Assert.Equal(0, f.Service.ApplyCalls);
            await RoutineWorkflowFake.ExecuteAsync(button.Command);
            Layout(window);
            Assert.True(item.IsApplied);
            Assert.False(button.IsEnabled);
            Assert.Equal(1, f.Service.ApplyCalls);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task SelectWorkspaceShowsVerifiedResultsOpensSeparatePreviewAndSavesExplicitly() => OnStaAsync(async () =>
    {
        var (vm, service) = await RoutineBatchViewModelTests.CreateMeasuredForPresentationAsync();
        var item = Assert.Single(vm.Items);
        var window = new OptimizationPreviewWindow();
        try
        {
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedScreen = Screen.Routines;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = vm;
            vm.Stage = 1;
            Layout(window);
            Assert.True(item.Report!.CanApply);
            Assert.Contains(Descendants(view).OfType<TextBlock>(), text => text.Text == item.ReportSummary);
            var resultPanel = Named<Border>(view, "RoutineTestResultPanel");
            Assert.Equal(Visibility.Visible, resultPanel.Visibility);
            Assert.Equal(Visibility.Collapsed, Assert.IsType<Border>(window.FindName("WorkspaceStatusBanner")).Visibility);
            Assert.Equal(Visibility.Collapsed, Named<Expander>(view, "RoutineSkippedExpander").Visibility);
            Assert.Equal(vm.Status, Named<TextBlock>(view, "RoutineWorkspaceStatus").Text);
            Assert.Contains(Descendants(view).OfType<TextBlock>(), text => text.Text.Contains("SELECT", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(Descendants(view).OfType<Button>(), button => Equals(button.Content, "Tesztadatbázis kiválasztása"));
            Assert.Contains(Descendants(view).OfType<Button>(), button => Equals(button.Content, "Mért tervek megnyitása") && button.IsEnabled);
            Assert.Single(service.Tests);
            resultPanel.BringIntoView(); Layout(window);
            SaveSnapshot((FrameworkElement)window.Content, "routine-select-test-results");

            var preview = Named<Button>(view, "RoutinePreviewButton");
            Assert.True(preview.IsEnabled);
            window.Show();
            var previewWindow = await OpenPreviewAsync(view, window);
            Layout(previewWindow);
            var definition = Named<RoutineDefinitionView>(previewWindow, "RoutineReplacementDefinition");
            Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(item.Plan.ReplacementDefinition), definition.DisplayText);
            Assert.Contains("DECLARE", definition.DisplayText);
            Assert.Contains("p_id", definition.DisplayText);
            previewWindow.Close();
            vm.Stage = 2; Layout(window);
            var apply = Named<Button>(view, "RoutineSaveSelectedButton");
            Assert.True(apply.IsEnabled);
            Assert.Equal(0, service.ApplyCalls);
            SaveSnapshot((FrameworkElement)window.Content, "routine-save-review");
            await RoutineWorkflowFake.ExecuteAsync(apply.Command);
            Layout(window);
            Assert.True(item.IsApplied);
            Assert.False(apply.IsEnabled);
            Assert.Equal("Kijelölt módosítások mentése", apply.Content);
            vm.Stage = 1; Layout(window);
            Assert.Equal(1, service.ApplyCalls);
            Assert.Equal(Visibility.Collapsed, Named<Border>(view, "RoutineItemStatusPanel").Visibility);
            Assert.Contains("1 rutin mentve", vm.Status);
            Assert.Equal(Visibility.Collapsed, Named<TextBlock>(view, "RoutineTestReadiness").Visibility);
            var feedback = Named<Border>(view, "RoutineAppliedPanel");
            Assert.Equal(Visibility.Visible, feedback.Visibility);
            feedback.BringIntoView(); Layout(window);
            SaveSnapshot((FrameworkElement)window.Content, "routine-update-success");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task EditingAnotherTestCaseRemovesOldResultAndSourceApplication() => OnStaAsync(async () =>
    {
        var (vm, service) = await RoutineBatchViewModelTests.CreateMeasuredForPresentationAsync();
        var item = Assert.Single(vm.Items);
        var window = new OptimizationPreviewWindow();
        try
        {
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedScreen = Screen.Routines;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = vm; vm.Stage = 1; Layout(window);
            await item.PrepareDefinitionDisplayAsync();
            Assert.True(item.CanSaveVerified);
            await RoutineWorkflowFake.ExecuteAsync(item.AddCaseCommand);
            Layout(window);
            Assert.Equal(2, item.Cases.Count);
            Assert.Null(item.Report);
            Assert.False(item.CanSaveVerified);
            Assert.False(item.CanTest);
            Assert.Equal(Visibility.Collapsed, Named<Border>(view, "RoutineTestResultPanel").Visibility);
            Assert.Single(service.Tests);
            Assert.Equal(0, service.ApplyCalls);
            SaveSnapshot((FrameworkElement)window.Content, "routine-multiple-test-cases");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task SwitchingRoutineWorkspacesKeepsTheSqlChangesHeaderStable() => OnStaAsync(async () =>
    {
        var changed = new RoutineWorkspaceFixture();
        await changed.Vm.LoadWithValuesAsync(changed.Catalog.Source, ["42"]);
        var unchanged = new RoutineWorkspaceFixture();
        unchanged.Service.ProduceChanges = false;
        await unchanged.Vm.LoadWithValuesAsync(unchanged.Catalog.Source, ["42"]);
        var empty = new RoutineWorkspaceFixture();
        var view = new RoutineBatchView();
        var window = new Window { Content = view };
        try
        {
            Layout(window);
            var expander = Assert.IsType<Expander>(view.FindName("RoutineSqlChangesExpander"));
            var heading = Assert.IsType<TextBlock>(view.FindName("RoutineSqlChangesHeading"));
            Assert.Same(heading, expander.Header);
            (object? Workspace, int? Count)[] contexts = [
                (changed.Vm, 1),
                (null, null),
                (empty.Vm, null),
                (unchanged.Vm, 0),
                (changed.Vm, 1)];
            foreach (var context in contexts)
            {
                // A DataContext öröklése a fejléc gyermekelemének cseréje nélkül frissítse a szöveget.
                view.DataContext = context.Workspace;
                Layout(window);
                Assert.Same(heading, expander.Header);
                Assert.Same(heading, view.FindName("RoutineSqlChangesHeading"));
                if (context.Count is { } count) Assert.Contains($"({count})", heading.Text);
                else Assert.Equal(Visibility.Collapsed, Assert.IsType<ScrollViewer>(view.FindName("RoutineSelectedContent")).Visibility);
            }
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task EmptyResultsStayAmberAndOfferDataBackedTestValues() => OnStaAsync(async () =>
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.EmptyArguments.Add("42");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        var window = new OptimizationPreviewWindow();
        try
        {
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedScreen = Screen.Routines;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = f.Vm; f.Vm.Stage = 1; Layout(window);
            var panel = Named<Border>(view, "RoutineTestResultPanel");
            Assert.False(item.Report!.CanApply);
            Assert.Equal(Color.FromRgb(255, 243, 206), Assert.IsType<SolidColorBrush>(panel.Background).Color);
            Assert.DoesNotContain("%", Assert.Single(item.TestResults).TimeChange);
            var suggest = Named<Button>(view, "RoutineSuggestTestCasesButton");
            Assert.True(suggest.IsEnabled);
            Assert.Equal("Tesztértékek javaslása", suggest.Content);
            var suggestEmpty = Named<Button>(view, "RoutineSuggestEmptyResultButton");
            Assert.Equal(Visibility.Visible, suggestEmpty.Visibility);
            Assert.True(suggestEmpty.IsEnabled);
            Assert.Same(suggest.Command, suggestEmpty.Command);
            panel.BringIntoView(); Layout(window);
            SaveSnapshot((FrameworkElement)window.Content, "routine-empty-results");

            await RoutineWorkflowFake.ExecuteAsync(suggestEmpty.Command);
            Layout(window);
            Assert.Equal(2, item.Cases.Count);
            Assert.Equal("42", item.Cases[0].Parameters[0].SqlValue);
            Assert.Equal("7", item.Cases[1].Parameters[0].SqlValue);
            Assert.Null(item.Report);
            Assert.Single(f.Service.Tests);
            Assert.Equal(0, f.Service.ApplyCalls);
            suggest.BringIntoView(); Layout(window);
            SaveSnapshot((FrameworkElement)window.Content, "routine-suggested-test-values");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task EmptyResultsWithoutParametersDoNotOfferTestValueSuggestions() => OnStaAsync(async () =>
    {
        var f = new RoutineWorkspaceFixture();
        f.Service.InputParameters = [];
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, []);
        var item = Assert.Single(f.Vm.Items);
        f.Service.TestReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task measurement = f.Vm.TestItemAsync(item);
        var report = RoutineWorkflowFake.Result(Assert.Single(f.Service.Tests));
        f.Service.TestReply.SetResult(report with
        {
            Cases = report.Cases.Select(result => result with
            {
                ResultCheck = new(ResultCheckStatus.MatchingRows, "Mindkét eredmény üres.", 0, 0)
            }).ToArray()
        });
        await measurement;
        f.Vm.Stage = 1;
        var view = new RoutineBatchView { DataContext = f.Vm };
        var window = new Window { Content = view };
        try
        {
            Layout(window);
            Assert.True(item.Report!.NeedsNonEmptyCase);
            Assert.Equal(Visibility.Visible, Named<Border>(view, "RoutineTestResultPanel").Visibility);
            Assert.Equal(Visibility.Collapsed, Named<Button>(view, "RoutineSuggestEmptyResultButton").Visibility);
            Assert.Contains("nincs bemeneti paramétere", item.ReportSummary);
            Assert.DoesNotContain("Kérj tesztérték", item.ReportSummary);
        }
        finally { window.Close(); }
    });

    private static async Task<RoutineDefinitionPreviewWindow> OpenPreviewAsync(RoutineBatchView view, Window owner)
    {
        Named<Button>(view, "RoutinePreviewButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 200 && !owner.OwnedWindows.OfType<RoutineDefinitionPreviewWindow>().Any(); i++)
            await Task.Delay(10);
        return Assert.Single(owner.OwnedWindows.OfType<RoutineDefinitionPreviewWindow>());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("verified")]
    [InlineData("empty")]
    public Task RoutineFeedbackHasReadableContrastInsideTheRealSelectedTab(string state) => OnStaAsync(async () =>
    {
        var f = new RoutineWorkspaceFixture();
        if (state == "empty") f.Service.EmptyArguments.Add("42");
        await f.Vm.LoadWithValuesAsync(f.Catalog.Source, state == "missing" ? [] : ["42"]);
        if (state != "missing") await f.Vm.ReviewAsync();
        var window = new OptimizationPreviewWindow();
        try
        {
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedScreen = Screen.Routines;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = f.Vm;
            f.Vm.Stage = 1;
            Layout(window);
            foreach (string name in new[] { "RoutineItemStatusPanel", "RoutineWorkspaceStatusPanel", "RoutineTestResultPanel" })
            {
                var panel = Assert.IsType<Border>(view.FindName(name));
                if (panel.Visibility != Visibility.Visible) continue;
                var background = Assert.IsType<SolidColorBrush>(panel.Background).Color;
                var texts = Descendants(panel).OfType<TextBlock>().Where(text => !InsideButton(text)).ToArray();
                Assert.NotEmpty(texts);
                foreach (var text in texts)
                    Assert.True(Contrast(Assert.IsType<SolidColorBrush>(text.Foreground).Color, background) >= 4.5, text.Text);
                panel.BringIntoView();
            }
            Layout(window);
            SaveSnapshot((FrameworkElement)window.Content, "routine-contrast-" + state);
        }
        finally { window.Close(); }
    });

    private static bool InsideButton(DependencyObject element)
    {
        for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is Button) return true;
        return false;
    }

    private static void SaveSnapshot(FrameworkElement content, string name) =>
        WpfTestHelpers.SaveSnapshot(content, name, new SolidColorBrush(Color.FromRgb(186, 203, 216)));

}
