using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public class PlanVisualizationWindowTests
{
    [Fact]
    public void Window_RendersAndCollapsesWithoutExecutingSql()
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
                var summary = new AnalysisSummaryWindow(new SqlPlanVisualizer.Desktop.ViewModels.AnalysisSummaryViewModel(result));
                summary.Measure(new Size(1250, 850));
                summary.Arrange(new Rect(0, 0, 1250, 850));
                var tabs = (TabControl)summary.FindName("ResultTabs");
                Assert.Equal(3, tabs.Items.Count);
                tabs.SelectedIndex = 1;
                summary.UpdateLayout();
                summary.Close();
                var rewrite = new SqlRewriteWindow(new SqlPlanVisualizer.Desktop.ViewModels.AnalysisSummaryViewModel(result));
                rewrite.Measure(new Size(1150, 800));
                rewrite.Arrange(new Rect(0, 0, 1150, 800));
                var rewriteTabs = (TabControl)rewrite.FindName("RewriteTabs");
                Assert.Equal(3, rewriteTabs.Items.Count);
                for (int i = 0; i < 3; i++)
                {
                    rewriteTabs.SelectedIndex = i;
                    rewrite.UpdateLayout();
                }
                var left = (SqlPlanVisualizer.Desktop.Controls.PlanGraphView)rewrite.FindName("OriginalGraph");
                var right = (SqlPlanVisualizer.Desktop.Controls.PlanGraphView)rewrite.FindName("SuggestedGraph");
                var otherChild = new PlanNode { NodeType = "Seq Scan", RelationName = "events", ActualLoops = 1 };
                child.ActualLoops = 100;
                left.Result = result;
                right.Result = new(new(new()
                {
                    StatementIndex = 1
                }, new(1, new PlanNode { NodeType = "Sort", Children = [otherChild] })), [], []);
                var rightCanvas = (Canvas)right.FindName("GraphCanvas");
                var rightRootCard = rightCanvas.Children.OfType<Border>().Last();
                ((DockPanel)rightRootCard.Child).Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Single(rightCanvas.Children.OfType<Border>());
                var leftCanvas = (Canvas)left.FindName("GraphCanvas");
                var leafButton = leftCanvas.Children.OfType<Border>().SelectMany(c => ((DockPanel)c.Child).Children.OfType<Button>()).Single(b => b.Content is StackPanel panel && panel.Children.OfType<TextBlock>().First().Text == "Seq Scan");
                leafButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Same(otherChild, right.SelectedNode);
                Assert.Equal(2, rightCanvas.Children.OfType<Border>().Count());
                Assert.Contains("kevesebbszer", ((TextBlock)rewrite.FindName("NodeComparisonExplanation")).Text);
                right.Result = null;
                Assert.Empty(((TextBlock)rewrite.FindName("NodeComparisonMetrics")).Text);
                rewrite.Close();
                result.IsOffline = true;
                var offlineVm = new SqlPlanVisualizer.Desktop.ViewModels.AnalysisSummaryViewModel(result);
                var offlineSummary = new AnalysisSummaryWindow(offlineVm);
                offlineSummary.Measure(new Size(1250, 850));
                offlineSummary.Arrange(new Rect(0, 0, 1250, 850));
                Assert.Equal(Visibility.Collapsed, ((TabItem)((TabControl)offlineSummary.FindName("ResultTabs")).Items[2]).Visibility);
                offlineSummary.Close();
                var offlineRewrite = new SqlRewriteWindow(offlineVm);
                offlineRewrite.Measure(new Size(1150, 800));
                offlineRewrite.Arrange(new Rect(0, 0, 1150, 800));
                Assert.False(((TabItem)((TabControl)offlineRewrite.FindName("RewriteTabs")).Items[1]).IsEnabled);
                Assert.False(((TabItem)((TabControl)offlineRewrite.FindName("RewriteTabs")).Items[2]).IsEnabled);
                offlineRewrite.Close();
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
