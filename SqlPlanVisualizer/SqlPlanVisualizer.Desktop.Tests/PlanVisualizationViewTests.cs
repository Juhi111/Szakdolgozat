using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public class PlanVisualizationViewTests
{
    [Fact]
    public void ActiveViewsRenderCollapseAndSwitchToOfflineWithoutExecutingSql()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var child = new PlanNode { NodeType = "Seq Scan", RelationName = "events" };
                var root = new PlanNode { NodeType = "Sort", Children = [child] };
                var result = new CombinedAnalysisResult(new(new()
                {
                    StatementIndex = 1
                }, new(1, root)), [], []);
                var explorer = new SqlPlanVisualizer.Desktop.Controls.PlanGraphView { Result = result };
                var window = new Window { Content = explorer };
                window.Measure(new Size(1440, 900));
                window.Arrange(new Rect(0, 0, 1440, 900));
                var canvas = (Canvas)explorer.FindName("GraphCanvas");
                Assert.Equal(2, canvas.Children.OfType<Border>().Count());
                var rootCard = canvas.Children.OfType<Border>().Last();
                var dock = (DockPanel)rootCard.Child;
                var toggle = dock.Children.OfType<Button>().First();
                toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Single(canvas.Children.OfType<Border>());
                Assert.Single(root.Children);
                explorer.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
                explorer.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Assert.Single(canvas.Children.OfType<Border>()); // A fül újratöltésekor az összecsukott ágak állapota megmarad.
                explorer.Result = null;
                Assert.Empty(canvas.Children);
                Assert.Empty(((StackPanel)explorer.FindName("Details")).Children);
                explorer.Result = new(new(new()
                {
                    StatementIndex = 1
                }, new(1, child)), [], []);
                Assert.Single(canvas.Children.OfType<Border>());
                var chart = new SqlPlanVisualizer.Desktop.Controls.BenchmarkChart();
                chart.Benchmark = new QueryBenchmark(Enumerable.Range(1, 3).Select(i => new BenchmarkSample(i, true, 20, 40)));
                chart.Measure(new Size(600, 250));
                chart.Arrange(new Rect(0, 0, 600, 250));
                chart.UpdateLayout();
                var plot = (Canvas)chart.FindName("Plot");
                var bars = plot.Children.OfType<System.Windows.Shapes.Rectangle>().ToArray();
                Assert.Equal(2, bars.Length);
                Assert.Equal(bars[0].Width * 2, bars[1].Width, 4);
                Assert.Equal(6, plot.Children.OfType<System.Windows.Shapes.Ellipse>().Count());
                chart.Benchmark = null;
                Assert.Empty(plot.Children);
                window.Close();
                var suggestion = new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" };
                var comparison = new SqlRewriteComparison(result, suggestion, new(1, new PlanNode { NodeType = "Index Scan", RelationName = "events" }), [], [], new() { StatementIndex = 1 });
                var vm = new QueryPlansViewModel();
                vm.ShowComparison(comparison);
                var view = new QueryPlansView { DataContext = vm };
                void Layout()
                {
                    view.Measure(new Size(1250, 850));
                    view.Arrange(new Rect(0, 0, 1250, 850));
                    view.UpdateLayout();
                    view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    view.UpdateLayout();
                }
                Layout();
                var singleGraph = (PlanGraphView)view.FindName("SingleGraph");
                var comparisonView = (PlanComparisonView)view.FindName("ComparisonGraph");
                Assert.Equal(Visibility.Visible, comparisonView.Visibility);
                Assert.Equal(Visibility.Collapsed, singleGraph.Visibility);
                Assert.True(vm.FocusNode(result, child));
                Layout();
                Assert.Same(child, ((PlanGraphView)comparisonView.FindName("OriginalGraph")).SelectedNode);
                result.IsOffline = true;
                vm.ShowOffline(result);
                Layout();
                Assert.True(vm.IsOfflineFile);
                Assert.True(vm.HasSinglePlan);
                Assert.Equal(Visibility.Visible, singleGraph.Visibility);
                Assert.Same(result, singleGraph.Result);
                Assert.Equal(Visibility.Collapsed, comparisonView.Visibility);
                Assert.Null(comparisonView.Comparison);
                Assert.Null(((PlanGraphView)comparisonView.FindName("OriginalGraph")).Result);
                Assert.Null(((PlanGraphView)comparisonView.FindName("SuggestedGraph")).Result);
                Assert.Equal(Visibility.Collapsed, ((Border)comparisonView.FindName("SelectedNodePanel")).Visibility);
                vm.ClearOffline();
                Layout();
                Assert.False(vm.HasPlan);
                Assert.Null(singleGraph.Result);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        if (error is not null)
            throw error;
    }
}
