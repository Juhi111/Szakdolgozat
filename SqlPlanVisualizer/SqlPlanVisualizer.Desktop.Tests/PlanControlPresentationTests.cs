using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class PlanControlPresentationTests
{
    [Fact]
    public Task NodeDetailsRemainReadableInsideAWhiteForegroundTab() => OnSta(() =>
    {
        var graph = new PlanGraphView { Result = Result() };
        var tab = new TabItem { Header = "Tervek", Foreground = Brushes.White, Content = graph };
        var host = new TabControl { Items = { tab } };
        Layout(host);
        var background = Assert.IsType<SolidColorBrush>(((Border)graph.FindName("DetailsBorder")).Background).Color;
        var details = (StackPanel)graph.FindName("Details");
        Assert.NotEmpty(details.Children.OfType<TextBlock>());
        Assert.Null(graph.FindName("SelectionCaption"));
        Assert.DoesNotContain(Descendants(graph).OfType<TextBlock>(), text => text.Text.StartsWith("↑ Sorok"));
        foreach (var text in details.Children.OfType<TextBlock>())
            Assert.True(Contrast(Assert.IsType<SolidColorBrush>(text.Foreground).Color, background) >= 4.5, text.Text);
        SaveScreenshot(host, "plan-node-details.png");
    });

    [Fact]
    public Task ComparisonKeepsTwoTabsAndShowsSelectionBesideThePlans() => OnSta(() =>
    {
        var original = Result();
        var suggested = Result(1);
        var comparison = new SqlRewriteComparison(original, new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" }, suggested.Pair.Plan, [], []);
        var view = new PlanComparisonView { Comparison = comparison };
        Layout(view);
        var tabs = (TabControl)view.FindName("ComparisonViews");
        var details = (Border)view.FindName("NodeComparisonPanel");
        var expander = (Expander)view.FindName("SelectionDetails");
        Assert.Equal(2, tabs.Items.Count);
        Assert.Null(view.FindName("SelectionViewTab"));
        Assert.Equal(Visibility.Collapsed, details.Visibility);
        Assert.False(expander.IsExpanded);

        var originalGraph = (PlanGraphView)view.FindName("OriginalGraph");
        var suggestedGraph = (PlanGraphView)view.FindName("SuggestedGraph");
        NodeButton(originalGraph, "Seq Scan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(view);
        Assert.Equal(Visibility.Visible, details.Visibility);
        Assert.False(expander.IsExpanded);
        Assert.Same(view.FindName("PlansViewTab"), tabs.SelectedItem);
        Assert.Contains("kevesebbszer", ((TextBlock)view.FindName("NodeComparisonExplanation")).Text);
        Assert.Same(suggested.Pair.Plan.Root.Children[0], suggestedGraph.SelectedNode);
        Assert.True(originalGraph.ActualHeight > 500);
        expander.IsExpanded = true;
        Layout(view);
        Assert.True(Contrast(Assert.IsType<SolidColorBrush>(((TextBlock)view.FindName("NodeComparisonTitle")).Foreground).Color, Assert.IsType<SolidColorBrush>(details.Background).Color) >= 4.5);
        SaveScreenshot(view, "plan-selection-details.png");

        view.FocusNode(original, original.Pair.Plan.Root);
        Assert.Contains("Sort", ((TextBlock)view.FindName("NodeComparisonMetrics")).Text);
        Assert.Same(suggested.Pair.Plan.Root, suggestedGraph.SelectedNode);
        tabs.SelectedItem = view.FindName("ChangesViewTab");
        view.Comparison = null;
        Layout(view);
        Assert.Same(view.FindName("ChangesViewTab"), tabs.SelectedItem);
        Assert.Equal(Visibility.Collapsed, details.Visibility);
        Assert.False(expander.IsExpanded);
    });

    [Fact]
    public Task ChangeCardExplainsBitmapBenefitAndFocusesBothPlans() => OnSta(() =>
    {
        var before = new PlanNode { NodeType = "Seq Scan", RelationName = "orders" };
        var after = new PlanNode { NodeType = "Bitmap Heap Scan", RelationName = "orders" };
        var original = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, before)), [], []);
        var view = new PlanComparisonView { Comparison = new(original, new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" }, new(1, after), [], []) };
        Layout(view);
        var tabs = (TabControl)view.FindName("ComparisonViews");
        tabs.SelectedItem = view.FindName("ChangesViewTab");
        Layout(view);
        Assert.Contains(Descendants(view).OfType<TextBlock>(), text => text.Text.Contains("sok felesleges olvasás"));
        SaveScreenshot(view, "plan-change-benefits.png");
        var button = Assert.Single(Descendants(view).OfType<Button>().Where(b => Equals(b.Content, "Mutasd a tervekben")));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(view);
        Assert.Same(view.FindName("PlansViewTab"), tabs.SelectedItem);
        Assert.Same(before, ((PlanGraphView)view.FindName("OriginalGraph")).SelectedNode);
        Assert.Same(after, ((PlanGraphView)view.FindName("SuggestedGraph")).SelectedNode);
        Assert.False(((Expander)view.FindName("SelectionDetails")).IsExpanded);
        SaveScreenshot(view, "plan-comparison-clean.png");
    });

    [Fact]
    public Task PlansViewOmitsProvenanceStripButKeepsSourceMetadata() => OnSta(() =>
    {
        var vm = new QueryPlansViewModel();
        vm.ShowAnalysis(Result());
        var view = new QueryPlansView { DataContext = vm };
        Layout(view);
        Assert.DoesNotContain(Descendants(view).OfType<TextBlock>(), text => text.Text == vm.SourceDescription);
        Assert.False(string.IsNullOrWhiteSpace(vm.SourceDescription));
        var graph = (PlanGraphView)view.FindName("SingleGraph");
        Assert.Equal(Visibility.Visible, graph.Visibility);
        Assert.True(graph.ActualHeight > 400);
    });

    private static CombinedAnalysisResult Result(double loops = 100) => new(new(new() { StatementIndex = 1 }, new(1,
        new PlanNode { NodeType = "Sort", Children = [new() { NodeType = "Seq Scan", RelationName = "events", ActualLoops = loops }] })), [], []);
    private static Button NodeButton(PlanGraphView graph, string type) => ((Canvas)graph.FindName("GraphCanvas")).Children.OfType<Border>()
        .SelectMany(card => ((DockPanel)card.Child).Children.OfType<Button>()).Single(button => button.Content is StackPanel content && content.Children.OfType<TextBlock>().First().Text == type);
    private static void Layout(FrameworkElement element)
    {
        element.Measure(new Size(1240, 800));
        element.Arrange(new Rect(0, 0, 1240, 800));
        element.UpdateLayout();
        element.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        element.UpdateLayout();
    }
    private static double Contrast(Color a, Color b)
    {
        static double Channel(byte c) { double n = c / 255.0; return n <= 0.04045 ? n / 12.92 : Math.Pow((n + 0.055) / 1.055, 2.4); }
        static double Luminance(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        double first = Luminance(a), second = Luminance(b);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }
    private static void SaveScreenshot(FrameworkElement element, string filename)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_WORKSPACE") is not { Length: > 0 } workspace) return;
        var bitmap = new RenderTargetBitmap(1240, 800, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(186, 203, 216)), null, new Rect(0, 0, 1240, 800));
            context.DrawImage(bitmap, new Rect(0, 0, 1240, 800));
        }
        var composed = new RenderTargetBitmap(1240, 800, 96, 96, PixelFormats.Pbgra32);
        composed.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(composed));
        var directory = Path.Combine(workspace, "TestResults", "Windows", "preview");
        Directory.CreateDirectory(directory);
        using var output = File.Create(Path.Combine(directory, filename));
        encoder.Save(output);
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var next in Descendants(child)) yield return next;
        }
    }
    private static Task OnSta(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { action(); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
