using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Views;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;
namespace SqlPlanVisualizer.Desktop.Tests;
public class ChangeStoryWindowTests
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
                var window = new SqlRewriteWindow(new AnalysisSummaryViewModel(result));
                var tab = (TabItem)window.FindName("ComparisonTab");
                tab.DataContext = new
                {
                    Comparison = comparison
                };
                ((TabControl)window.FindName("RewriteTabs")).SelectedItem = tab;
                var root = (FrameworkElement)window.Content;
                void Layout()
                {
                    root.Measure(new Size(1400, 950));
                    root.Arrange(new Rect(0, 0, 1400, 950));
                    root.UpdateLayout();
                }
                Layout();
                var details = (Border)window.FindName("NodeComparisonPanel");
                Assert.Equal(Visibility.Collapsed, details.Visibility);
                var views = (TabControl)window.FindName("ComparisonViews");
                Assert.IsType<Grid>(tab.Content);
                Assert.Empty(Descendants((DependencyObject)((TabItem)window.FindName("PlansViewTab")).Content).OfType<ScrollViewer>().Where(scroll => Descendants(scroll).OfType<SqlPlanVisualizer.Desktop.Controls.PlanGraphView>().Any()));
                views.SelectedItem = window.FindName("ChangesViewTab");
                Layout();
                var buttons = Descendants(root).OfType<Button>().Where(x => x.Content as string == "Mutasd a tervekben").ToArray();
                Assert.Equal(3, buttons.Length);
                buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
                Assert.Equal(Visibility.Visible, details.Visibility);
                Assert.Same(window.FindName("PlansViewTab"), views.SelectedItem);
                Assert.True(((TabItem)window.FindName("SelectionViewTab")).IsEnabled);
                Assert.True(((SqlPlanVisualizer.Desktop.Controls.PlanGraphView)window.FindName("OriginalGraph")).ActualHeight > 200);
                Assert.Contains("Eredeti:", ((TextBlock)window.FindName("NodeComparisonExplanation")).Text);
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
                    views.SelectedItem = window.FindName("ChangesViewTab");
                    Layout();
                    ((ScrollViewer)window.FindName("ChangesScroll")).ScrollToTop();
                    Layout();
                    bitmap = new RenderTargetBitmap(1400, 950, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using (var file = File.Create(Path.Combine(dir, "comparison-cards.png")))
                        encoder.Save(file);
                }
                window.Close();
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
