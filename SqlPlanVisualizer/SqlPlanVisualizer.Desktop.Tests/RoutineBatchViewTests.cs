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
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        await f.Vm.TestAllAsync();
        await f.Vm.ApplyAllAsync();
        var view = new RoutineBatchView { DataContext = f.Vm };
        var window = new Window { Content = view, Width = 1300, Height = 850 };
        try
        {
            Layout(window);
            Assert.Equal(Visibility.Visible, Named<Border>(view, "RoutineAppliedPanel").Visibility);
            Assert.Equal(Visibility.Visible, Named<ScrollViewer>(view, "RoutineSelectedContent").Visibility);
            f.Catalog.ScanReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var scan = f.Vm.ScanAsync();
            Layout(window);
            Assert.False(f.Vm.HasSelectedItem);
            Assert.Equal(Visibility.Collapsed, Named<ScrollViewer>(view, "RoutineSelectedContent").Visibility);
            var cancel = Named<Button>(view, "RoutineCancelButton");
            Assert.True(cancel.IsEnabled);
            Assert.Equal(Color.FromRgb(242, 171, 85), Assert.IsType<SolidColorBrush>(cancel.Background).Color);
            f.Catalog.ScanReply.SetResult([]);
            await scan;
            Layout(window);
            Assert.False(cancel.IsEnabled);
            Assert.Equal(Visibility.Collapsed, Named<ScrollViewer>(view, "RoutineSelectedContent").Visibility);
            f.Catalog.ScanReply = null;
            await f.Vm.ScanAsync();
            Layout(window);
            Assert.True(f.Vm.HasSelectedItem);
            Assert.Equal(Visibility.Visible, Named<ScrollViewer>(view, "RoutineSelectedContent").Visibility);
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
        await f.Vm.LoadSelectedAsync(new(new(1, "public", "daily_orders", "f", "p_day date"), definition), ["'2025-01-01'"]);
        var item = Assert.Single(f.Vm.Items);
        string replacement = item.Plan.ReplacementDefinition;
        var window = new OptimizationPreviewWindow();
        try
        {
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedTabIndex = 7;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = f.Vm;
            await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
            Layout(window);
            var text = Named<RoutineDefinitionView>(view, "RoutineReplacementDefinition");
            Assert.True(text.IsReadOnly);
            Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(replacement), text.DisplayText);
            Assert.Contains("\nWHERE", text.DisplayText.Replace("\r\n", "\n", StringComparison.Ordinal));
            Assert.Contains("\nRETURNS TABLE", text.DisplayText.Replace("\r\n", "\n", StringComparison.Ordinal));
            Assert.Equal(replacement, item.Plan.ReplacementDefinition);
            Assert.Equal(definition, item.Plan.Source.Definition);
            var summary = Named<ItemsControl>(view, "RoutineChangeSummary");
            Assert.Equal(item.ChangeSummary, summary.Items.Cast<SqlRewriteExplanation>());
            Assert.Contains(Descendants(summary).OfType<TextBlock>(), block => block.Text == item.ChangeSummary[0].Change);
            Assert.DoesNotContain(Descendants(view).OfType<Expander>(), expander => Equals(expander.Header, "Eredeti teljes definíció"));
            Assert.Empty(f.Service.Tests);
            Assert.Equal(0, f.Service.ApplyCalls);
            Named<Border>(view, "RoutineReplacementPreviewPanel").BringIntoView(); Layout(window);
            SaveSnapshot((FrameworkElement)window.Content, "routine-formatted-definition");
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task BulkTestValueActionTargetsTheWholeWorkspaceWithoutStartingMeasurements() => OnStaAsync(async () =>
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = [f.Catalog.Source, RoutineWorkflowFake.Source(2, "second")];
        var view = new RoutineBatchView { DataContext = f.Vm };
        var window = new Window { Content = view };
        try
        {
            Layout(window);
            var button = Named<Button>(view, "RoutineSuggestAllTestCasesButton");
            Assert.False(button.IsEnabled);
            Assert.Same(f.Vm.SuggestAllTestCasesCommand, button.Command);
            await f.Vm.ScanAsync(); Layout(window);
            Assert.True(button.IsEnabled);
            var list = Named<ListBox>(view, "RoutineList");
            var labels = Descendants(list).OfType<TextBlock>().Select(block => block.Text).ToArray();
            Assert.All(f.Vm.Items, item => Assert.Contains(item.ListTitle, labels));
            Assert.DoesNotContain(labels, text => f.Vm.Items.Any(item => text == item.Title || text == item.Status));
            Assert.Equal(2, labels.Count(text => text == "Tesztelhető"));
            Assert.Empty(f.Service.Suggestions);
            await RoutineWorkflowFake.ExecuteAsync(button.Command);
            Layout(window);
            Assert.Equal(new uint[] { 1, 2 }, f.Service.Suggestions.Select(call => call.Plan.Source.Routine.Oid));
            Assert.All(f.Vm.Items, item => Assert.Equal("7", Assert.Single(Assert.Single(item.Cases).Parameters).SqlValue));
            Assert.Empty(f.Service.Tests);
            Assert.Equal(0, f.Service.ApplyCalls);
            SaveSnapshot((FrameworkElement)window.Content, "routine-bulk-test-values");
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
            var button = Named<Button>(view, "RoutineApplyAllButton");
            Assert.Same(f.Vm.ApplyAllCommand, button.Command);
            Assert.False(button.IsEnabled);
            await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
            Layout(window);
            Assert.False(button.IsEnabled);
            Assert.Equal(Visibility.Collapsed, Named<TextBlock>(view, "RoutineTestReadiness").Visibility);

            var item = Assert.Single(f.Vm.Items);
            await f.Vm.TestItemAsync(item);
            Layout(window);
            Assert.True(button.IsEnabled);
            Assert.False(item.IsPreviewVisible);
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
    public Task SelectWorkspaceShowsVerifiedResultsAndRequiresExplicitPreviewAndApply() => OnStaAsync(async () =>
    {
        var (vm, service) = await RoutineBatchViewModelTests.CreateMeasuredForPresentationAsync();
        var item = Assert.Single(vm.Items);
        var window = new OptimizationPreviewWindow();
        try
        {
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedTabIndex = 7;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = vm;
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
            await RoutineWorkflowFake.ExecuteAsync(preview.Command);
            Layout(window);
            Assert.True(item.IsPreviewVisible);
            var definition = Named<RoutineDefinitionView>(view, "RoutineReplacementDefinition");
            Assert.Equal(SqlDisplayFormatter.FormatRoutineDefinition(item.Plan.ReplacementDefinition), definition.DisplayText);
            Assert.Contains("DECLARE", definition.DisplayText);
            Assert.Contains("p_id", definition.DisplayText);
            var apply = Named<Button>(view, "RoutineApplyButton");
            Assert.True(apply.IsEnabled);
            Assert.Equal(0, service.ApplyCalls);
            Named<Border>(view, "RoutineReplacementPreviewPanel").BringIntoView(); Layout(window);
            SaveSnapshot((FrameworkElement)window.Content, "routine-select-preview");
            await RoutineWorkflowFake.ExecuteAsync(apply.Command);
            Layout(window);
            Assert.True(item.IsApplied);
            Assert.False(apply.IsEnabled);
            Assert.Equal("Módosítás mentve", apply.Content);
            Assert.Equal(1, service.ApplyCalls);
            Assert.Equal(Visibility.Collapsed, Named<Border>(view, "RoutineItemStatusPanel").Visibility);
            Assert.Equal(Visibility.Collapsed, Named<Border>(view, "RoutineWorkspaceStatusPanel").Visibility);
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
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedTabIndex = 7;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = vm; Layout(window);
            await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
            Assert.True(item.CanApply);
            await RoutineWorkflowFake.ExecuteAsync(item.AddCaseCommand);
            Layout(window);
            Assert.Equal(2, item.Cases.Count);
            Assert.Null(item.Report);
            Assert.False(item.CanApply);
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
        await changed.Vm.LoadSelectedAsync(changed.Catalog.Source, ["42"]);
        var unchanged = new RoutineWorkspaceFixture();
        unchanged.Service.ProduceChanges = false;
        await unchanged.Vm.LoadSelectedAsync(unchanged.Catalog.Source, ["42"]);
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
                (changed.Vm, 1), (null, null), (empty.Vm, null), (unchanged.Vm, 0), (changed.Vm, 1)];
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
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        await f.Vm.TestItemAsync(item);
        var window = new OptimizationPreviewWindow();
        try
        {
            Assert.IsType<QuickOptimizationViewModel>(window.DataContext).SelectedTabIndex = 7;
            Layout(window);
            var view = Assert.IsType<RoutineBatchView>(((TabControl)window.FindName("ScreenTabs")).SelectedContent);
            view.DataContext = f.Vm; Layout(window);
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
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, []);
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

    private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement => Descendants(root).OfType<T>().Single(element => element.Name == name);

    private static void Layout(Window window)
    {
        var content = (FrameworkElement)window.Content;
        content.Measure(new Size(1180, 780));
        content.Arrange(new Rect(0, 0, 1180, 780));
        content.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        content.UpdateLayout();
    }
    private static void SaveSnapshot(FrameworkElement content, string name)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        var bitmap = new RenderTargetBitmap(1180, 780, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(186, 203, 216)), null, new Rect(0, 0, 1180, 780));
            context.DrawImage(bitmap, new Rect(0, 0, 1180, 780));
        }
        var composed = new RenderTargetBitmap(1180, 780, 96, 96, PixelFormats.Pbgra32);
        composed.Render(visual);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(composed));
        string directory = Path.Combine(workspace, "TestResults", "Windows", "preview");
        Directory.CreateDirectory(directory);
        using var output = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(output);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i); yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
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
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }
}
