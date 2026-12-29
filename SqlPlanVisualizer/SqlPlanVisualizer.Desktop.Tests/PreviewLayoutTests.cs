using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using SqlPlanVisualizer.Desktop.Views.OptimizationPreview;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class PreviewLayoutTests
{
    [Theory]
    [InlineData(1240, 880)]
    [InlineData(980, 700)]
    public Task SqlEditorAndPrimaryActionFitWithoutOuterScrolling(double width, double height) => OnSta(() =>
    {
        var window = new OptimizationPreviewWindow();
        try
        {
            Layout(window, width, height);
            var panel = (Grid)window.FindName("QuickInputPanel");
            var editor = (TextBox)window.FindName("QuickSqlEditor");
            var action = (Button)window.FindName("OptimizeAndCompareButton");
            Assert.DoesNotContain(Ancestors(panel), item => item is ScrollViewer);
            Assert.True(editor.ActualHeight >= 150, $"SQL editor height: {editor.ActualHeight}");
            var top = action.TransformToAncestor(panel).Transform(new Point(0, 0));
            Assert.InRange(top.Y + action.ActualHeight, 0, panel.ActualHeight + 1);
            Assert.True(action.ActualWidth > 200);
            var vm = Assert.IsType<QuickOptimizationViewModel>(window.DataContext);
            Assert.Same(vm.OptimizeAndMeasureCommand, action.Command);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task TaskTabsIncludeKnowledgeAndRoutineWorkspaceWithoutRunningCommands() => OnSta(() =>
    {
        var window = new OptimizationPreviewWindow();
        try
        {
            Layout(window, 1240, 880);
            var tabs = (TabControl)window.FindName("ScreenTabs");
            Assert.Equal(new[] { "SQL és rutin", "Eredmények", "Tervek", "Javasolt SQL", "Részletek", "Tudástár", "Gyakorlótér", "Rutinok" }, tabs.Items.Cast<TabItem>().Where(t => t.Visibility == Visibility.Visible).Select(t => t.Header?.ToString()));
            var menu = (Menu)window.FindName("MainMenu");
            var items = MenuItems(menu.Items).ToArray();
            Assert.DoesNotContain(items, i => Equals(i.Header, "_Nézet") || Equals(i.Header, "_Elemzés"));
            Assert.DoesNotContain(items, i => Equals(i.Header, "SQL megnyitása…") || Equals(i.Header, "EXPLAIN JSON megnyitása…"));
            var archive = menu.Items.Cast<MenuItem>().Single(i => Equals(i.Header, "A_rchív"));
            Assert.Equal(new[] { "Offline elemzés", "Mentett előzmények" }, archive.Items.Cast<MenuItem>().Select(i => i.Header?.ToString()));
            var database = menu.Items.Cast<MenuItem>().Single(i => Equals(i.Header, "_Adatbázis"));
            Assert.Equal(new[] { "Kapcsolat beállítása…", "Kiválasztott kapcsolat…", "Kapcsolat elfelejtése" }, database.Items.Cast<MenuItem>().Select(i => i.Header?.ToString()));
            Assert.Single(items.Where(i => Equals(i.Tag, Screen.History)));
            Assert.DoesNotContain(items, i => Equals(i.Tag, "diagnostics"));
            Assert.All(items.Where(i => i.Tag is Screen), i => Assert.Null(i.Command));
            Assert.Contains(items, i => Equals(i.Header, "Alkalmazás beállításai…"));
            var vm = Assert.IsType<QuickOptimizationViewModel>(window.DataContext);
            Assert.Same(vm.ClearWorkspaceCommand, items.Single(i => Equals(i.Header, "Felület ürítése")).Command);
            tabs.SelectedItem = window.FindName("SuggestedSqlTab");
            Layout(window, 1240, 880);
            vm.OpenKnowledge("DATE_CAST_RANGE_REWRITE");
            Layout(window, 1240, 880);
            var knowledgeTab = Assert.IsType<TabItem>(window.FindName("KnowledgeTab"));
            Assert.Equal(Visibility.Visible, knowledgeTab.Visibility);
            Assert.True(knowledgeTab.ActualWidth > 0);
            Assert.Same(knowledgeTab, tabs.SelectedItem);
            Assert.NotNull(vm.Knowledge.SelectedArticle);
            Assert.Equal(Visibility.Collapsed, ((Border)window.FindName("WorkspaceStatusBanner")).Visibility);
            vm.BackCommand.Execute(null);
            Layout(window, 1240, 880);
            Assert.Same(window.FindName("SuggestedSqlTab"), tabs.SelectedItem);
            Assert.Equal(Visibility.Visible, ((Border)window.FindName("WorkspaceStatusBanner")).Visibility);
            items.Single(i => Equals(i.Tag, Screen.Practice)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Layout(window, 1240, 880);
            Assert.Same(window.FindName("PracticeTab"), tabs.SelectedItem);
            Assert.IsType<PracticeView>(tabs.SelectedContent);
            Assert.Equal(Visibility.Collapsed, ((Border)window.FindName("WorkspaceStatusBanner")).Visibility);
            items.Single(i => Equals(i.Tag, Screen.Offline)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Layout(window, 1240, 880);
            Assert.Same(window.FindName("OfflineTab"), tabs.SelectedItem);
            Assert.False(vm.Offline.IsBusy);
            Assert.Empty(vm.Offline.Plans);
            items.Single(i => Equals(i.Tag, Screen.History)).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Layout(window, 1240, 880);
            Assert.Same(window.FindName("HistoryTab"), tabs.SelectedItem);
            tabs.SelectedItem = window.FindName("DetailsTab");
            Layout(window, 1240, 880);
            Assert.Null(window.FindName("ShowDiagnosticsButton"));
            Assert.Null(window.FindName("DiagnosticsTab"));
            var findings = (DiagnosticsView)window.FindName("AnalysisFindings");
            Assert.Same(vm.Diagnostics, findings.DataContext);
            Assert.True(((Expander)window.FindName("AnalysisFindingsExpander")).IsExpanded);
            Assert.Same(window.FindName("DetailsTab"), tabs.SelectedItem);
            Assert.Empty(vm.Diagnostics.Items);
            tabs.SelectedItem = window.FindName("RoutineBatchTab");
            Layout(window, 1240, 880);
            Assert.Same(window.FindName("RoutineBatchTab"), tabs.SelectedItem);
            Assert.IsType<RoutineBatchView>(tabs.SelectedContent);
            var routineView = tabs.SelectedContent;
            tabs.SelectedItem = window.FindName("PlansTab");
            Layout(window, 1240, 880);
            var routineTab = Assert.IsType<TabItem>(window.FindName("RoutineBatchTab"));
            Assert.Equal(Visibility.Visible, routineTab.Visibility);
            Assert.True(routineTab.ActualWidth > 0);
            tabs.SelectedItem = routineTab;
            Layout(window, 1240, 880);
            Assert.Same(routineView, tabs.SelectedContent);
            Assert.False(vm.RoutineBatch.IsBusy);
            tabs.SelectedItem = window.FindName("QuickTab");
            vm.InputSourceTabIndex = 2;
            Layout(window, 1240, 880);
            Assert.Equal(Screen.Input, vm.SelectedScreen);
            Assert.Equal(2, vm.InputSourceTabIndex);
            var useRoutine = (Button)window.FindName("UseSelectedRoutineButton");
            Assert.Equal(Visibility.Visible, useRoutine.Visibility);
            Assert.True(useRoutine.ActualHeight > 0);
            Assert.Same(vm.OptimizeSelectedRoutineCommand, useRoutine.Command);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ReorderedTabsStillNavigateByScreenIdentity() => OnSta(() =>
    {
        var window = new OptimizationPreviewWindow();
        try
        {
            Layout(window, 1240, 880);
            var tabs = (TabControl)window.FindName("ScreenTabs");
            var knowledge = (TabItem)window.FindName("KnowledgeTab");
            tabs.Items.Remove(knowledge);
            tabs.Items.Insert(0, knowledge);
            var vm = Assert.IsType<QuickOptimizationViewModel>(window.DataContext);
            vm.SelectedScreen = Screen.Suggestions;
            Layout(window, 1240, 880);
            Assert.Same(window.FindName("SuggestedSqlTab"), tabs.SelectedItem);
            vm.OpenKnowledge("DATE_CAST_RANGE_REWRITE");
            Layout(window, 1240, 880);
            Assert.Same(knowledge, tabs.SelectedItem);
            Assert.Equal(Screen.Knowledge, vm.SelectedScreen);
            vm.GoBack();
            Layout(window, 1240, 880);
            Assert.Same(window.FindName("SuggestedSqlTab"), tabs.SelectedItem);
        }
        finally { window.Close(); }
    });

    private static IEnumerable<MenuItem> MenuItems(ItemCollection items)
    {
        foreach (var item in items.OfType<MenuItem>())
        {
            yield return item;
            foreach (var child in MenuItems(item.Items)) yield return child;
        }
    }
    private static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        while (VisualTreeHelper.GetParent(child) is { } parent) { yield return parent; child = parent; }
    }
}
