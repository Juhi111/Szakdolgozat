using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.Views;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;
namespace SqlPlanVisualizer.Desktop.Tests;
public class PlanChangeStoryViewTests
{
    [Fact]
    public void StoryButtonsFocusBothPlansAndDetailsStartHidden()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var a = new PlanNode { NodeType = "Nested Loop", Children = [new() { NodeType = "Seq Scan", RelationName = "orders" }, new() { NodeType = "Index Scan", RelationName = "customers" }] };
                var b = new PlanNode { NodeType = "Hash Join", Children = [new() { NodeType = "Bitmap Heap Scan", RelationName = "orders" }, new() { NodeType = "Seq Scan", RelationName = "customers" }] };
                var result = new CombinedAnalysisResult(new(new()
                {
                    StatementIndex = 1
                }, new(1, a)), [], []);
                var suggestion = new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" };
                var comparison = new SqlRewriteComparison(result, suggestion, new(1, b), [], []);
                var vm = new QueryPlansViewModel();
                vm.ShowComparison(comparison);
                var root = new QueryPlansView { DataContext = vm };
                var view = (PlanComparisonView)root.FindName("ComparisonGraph");
                void Layout()
                {
                    root.Measure(new Size(1400, 950));
                    root.Arrange(new Rect(0, 0, 1400, 950));
                    root.UpdateLayout();
                    root.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    root.UpdateLayout();
                }
                Layout();
                var details = (Border)view.FindName("SelectedNodePanel");
                Assert.Equal(Visibility.Collapsed, details.Visibility);
                var views = (TabControl)view.FindName("ComparisonViews");
                Assert.Equal(2, views.Items.Count);
                Assert.Empty(Descendants((DependencyObject)((TabItem)view.FindName("PlansViewTab")).Content).OfType<ScrollViewer>().Where(scroll => Descendants(scroll).OfType<PlanGraphView>().Any()));
                views.SelectedItem = view.FindName("ChangesViewTab");
                Layout();
                var buttons = Descendants(root).OfType<Button>().Where(x => x.Content as string == "Mutasd a tervekben").ToArray();
                Assert.Equal(3, buttons.Length);
                var originalGraph = (PlanGraphView)view.FindName("OriginalGraph");
                var suggestedGraph = (PlanGraphView)view.FindName("SuggestedGraph");
                foreach (var button in buttons)
                {
                    var story = Assert.IsType<PlanChangeStory>(button.DataContext);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Layout();
                    Assert.Same(view.FindName("PlansViewTab"), views.SelectedItem);
                    Assert.Same(Assert.Single(story.OriginalNodes), originalGraph.SelectedNode);
                    Assert.Same(Assert.Single(story.SuggestedNodes), suggestedGraph.SelectedNode);
                    Assert.Equal(Visibility.Collapsed, details.Visibility);
                    Assert.True(originalGraph.ActualHeight > 200);
                }
                Assert.Equal(2, a.Children.Count);
                Assert.Equal(2, b.Children.Count);
                Assert.Same(result.Pair.Plan, originalGraph.Result!.Pair.Plan);
                Assert.Same(comparison.SuggestedPlan, suggestedGraph.Result!.Pair.Plan);
                string? workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
                if (workspace is not null)
                {
                    var bitmap = new RenderTargetBitmap(1400, 950, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    var dir = Path.Combine(workspace, "TestResults", "Windows", "knowledge");
                    Directory.CreateDirectory(dir);
                    using (var file = File.Create(Path.Combine(dir, "comparison-stories.png")))
                        encoder.Save(file);
                    views.SelectedItem = view.FindName("ChangesViewTab");
                    Layout();
                    ((ScrollViewer)view.FindName("ChangesScroll")).ScrollToTop();
                    Layout();
                    bitmap = new RenderTargetBitmap(1400, 950, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var file = File.Create(Path.Combine(dir, "comparison-cards.png")))
                        encoder.Save(file);
                }
                vm.Clear();
                Layout();
                Assert.Null(originalGraph.Result);
                Assert.Null(suggestedGraph.Result);
                Assert.Equal(Visibility.Collapsed, details.Visibility);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        if (error is not null)
            throw error;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject p)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(p); i++)
        {
            var c = VisualTreeHelper.GetChild(p, i);
            yield return c;
            foreach (var n in Descendants(c))
                yield return n;
        }
    }
}
