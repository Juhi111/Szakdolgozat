using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;
using System.Runtime.CompilerServices;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class PlanControlPresentationTests
{
    [Fact]
    public Task ClearingAPlanClearsSelectionAndReturningToALivePlanRestoresItsView() => OnSta(() =>
    {
        var result = Result();
        var graph = new PlanGraphView { Result = result };
        Layout(graph);
        NodeButton(graph, "Seq Scan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var selected = graph.SelectedNode;
        var zoom = (ScaleTransform)graph.FindName("GraphScale");
        zoom.ScaleX = zoom.ScaleY = 0.7;
        graph.Result = null;
        Layout(graph);
        Assert.Null(graph.SelectedNode);
        Assert.Empty(((StackPanel)graph.FindName("Details")).Children);
        Assert.Empty(((Canvas)graph.FindName("GraphCanvas")).Children);
        graph.Result = result;
        Layout(graph);
        Assert.Same(selected, graph.SelectedNode);
        Assert.Equal(0.7, zoom.ScaleX);
        Assert.Equal(0.7, zoom.ScaleY);
    });

    [Fact]
    public Task ClearedPlanCanBeCollectedWhileTheGraphControlRemainsAlive() => OnSta(() =>
    {
        var graph = new PlanGraphView();
        var oldPlan = ShowAndClearPlan(graph);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(oldPlan.IsAlive);
        GC.KeepAlive(graph);
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ShowAndClearPlan(PlanGraphView graph)
    {
        var result = Result();
        var weak = new WeakReference(result.Pair.Plan);
        graph.Result = result;
        Layout(graph);
        graph.Result = null;
        Layout(graph);
        return weak;
    }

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
    public Task ComparisonShowsTheClickedNodeGuideWithoutSelectingACounterpart() => OnSta(() =>
    {
        var original = Result();
        var suggested = Result(1);
        var comparison = new SqlRewriteComparison(original, new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" }, suggested.Pair.Plan, [], []);
        var view = new PlanComparisonView { Comparison = comparison };
        Layout(view);
        var tabs = (TabControl)view.FindName("ComparisonViews");
        var details = (Border)view.FindName("SelectedNodePanel");
        Assert.Equal(2, tabs.Items.Count);
        Assert.Null(view.FindName("SelectionViewTab"));
        Assert.Equal(Visibility.Collapsed, details.Visibility);
        Assert.Null(view.FindName("SelectionDetails"));
        Assert.Null(view.FindName("NodeComparisonMetrics"));

        var originalGraph = (PlanGraphView)view.FindName("OriginalGraph");
        var suggestedGraph = (PlanGraphView)view.FindName("SuggestedGraph");
        var untouchedSuggestedNode = suggestedGraph.SelectedNode;
        NodeButton(originalGraph, "Seq Scan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(view);
        Assert.Equal(Visibility.Visible, details.Visibility);
        Assert.Same(view.FindName("PlansViewTab"), tabs.SelectedItem);
        Assert.Equal("Eredeti terv • Seq Scan • events", ((TextBlock)view.FindName("SelectedNodeTitle")).Text);
        AssertGuide((StackPanel)view.FindName("SelectedNodeDetails"));
        Assert.Same(untouchedSuggestedNode, suggestedGraph.SelectedNode);
        Assert.True(originalGraph.ActualHeight > 300);
        Assert.True(Contrast(Assert.IsType<SolidColorBrush>(((TextBlock)view.FindName("SelectedNodeTitle")).Foreground).Color, Assert.IsType<SolidColorBrush>(details.Background).Color) >= 4.5);
        SaveScreenshot(view, "plan-selection-details.png");

        view.FocusNode(original, original.Pair.Plan.Root);
        Assert.Contains("Eredeti terv • Sort", ((TextBlock)view.FindName("SelectedNodeTitle")).Text);
        Assert.Same(untouchedSuggestedNode, suggestedGraph.SelectedNode);
        NodeButton(suggestedGraph, "Seq Scan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(view);
        Assert.Equal("Javasolt terv • Seq Scan • events", ((TextBlock)view.FindName("SelectedNodeTitle")).Text);
        Assert.Same(original.Pair.Plan.Root, originalGraph.SelectedNode);
        tabs.SelectedItem = view.FindName("ChangesViewTab");
        view.Comparison = null;
        Layout(view);
        Assert.Same(view.FindName("ChangesViewTab"), tabs.SelectedItem);
        Assert.Equal(Visibility.Collapsed, details.Visibility);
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
        Assert.Equal(Visibility.Collapsed, ((Border)view.FindName("SelectedNodePanel")).Visibility);
        SaveScreenshot(view, "plan-comparison-clean.png");
    });

    [Fact]
    public Task EstimatedNodeShowsUsefulGuideWithoutInventingFindings() => OnSta(() =>
    {
        var node = new PlanNode { NodeType = "Bitmap Heap Scan", RelationName = "orders", PlanRows = 27 };
        var graph = new PlanGraphView { Result = new(new(new() { StatementIndex = 1 }, new(1, node)), [], []) };
        Layout(graph);
        var details = (StackPanel)graph.FindName("Details");
        AssertGuide(details);
        Assert.DoesNotContain(Descendants(details).OfType<TextBlock>(), text => text.Text.Contains("nincs külön javaslat"));
        Assert.Empty(Descendants(details).OfType<KnowledgeLinkButton>());
        SaveScreenshot(graph, "estimated-node-guide.png");
    });

    [Fact]
    public Task RowHelpExplainsTheSelectedNodesOwnValuesWithoutOpeningTheMismatchArticle() => OnSta(() =>
    {
        var child = new PlanNode { NodeType = "Index Scan", PlanRows = 41, ActualRows = 9, ActualLoops = 1 };
        var root = new PlanNode { NodeType = "Sort", PlanRows = 23, ActualRows = 7, ActualLoops = 1, Children = [child] };
        var graph = new PlanGraphView { Result = new(new(new() { StatementIndex = 1 }, new(1, root)), [], []) };
        Layout(graph);
        var firstHelp = RowHelp(graph);
        firstHelp.IsExpanded = true;
        Layout(graph);
        var firstText = string.Join(" ", Descendants(firstHelp).OfType<TextBlock>().Select(text => text.Text));
        Assert.Contains("23", firstText);
        Assert.Contains("7", firstText);
        Assert.DoesNotContain(Descendants(graph).OfType<KnowledgeLinkButton>(), link => link.RuleId == "ROW_ESTIMATE_MISMATCH");

        NodeButton(graph, "Index Scan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(graph);
        var secondHelp = RowHelp(graph);
        secondHelp.IsExpanded = true;
        Layout(graph);
        var secondText = string.Join(" ", Descendants(secondHelp).OfType<TextBlock>().Select(text => text.Text));
        Assert.Contains("41", secondText);
        Assert.Contains("9", secondText);
        Assert.NotEqual(firstText, secondText);
        Assert.DoesNotContain(Descendants(graph).OfType<KnowledgeLinkButton>(), link => link.RuleId == "ROW_ESTIMATE_MISMATCH");
        SaveScreenshot(graph, "node-row-help.png");
    });

    [Fact]
    public Task ComparisonPreservesAndShowsNodeAndLinkedSqlFindingsOnBothSides() => OnSta(() =>
    {
        var original = ResultWithFindings("Seq Scan", "Eredeti megfigyelés", "Eredeti SQL-kapcsolat");
        var suggested = ResultWithFindings("Bitmap Heap Scan", "Javasolt megfigyelés", "Javasolt SQL-kapcsolat");
        var comparison = new SqlRewriteComparison(original, new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" }, suggested.Pair.Plan, [], suggested.PlanFindings);
        var vm = new QueryPlansViewModel();
        vm.ShowComparison(comparison, original, suggested);
        var view = new QueryPlansView { DataContext = vm };
        Layout(view);
        var comparisonView = (PlanComparisonView)view.FindName("ComparisonGraph");
        var originalGraph = (PlanGraphView)comparisonView.FindName("OriginalGraph");
        var suggestedGraph = (PlanGraphView)comparisonView.FindName("SuggestedGraph");
        Assert.Same(original, originalGraph.Result);
        Assert.Same(suggested, suggestedGraph.Result);
        NodeButton(originalGraph, "Seq Scan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(view);
        var details = (StackPanel)comparisonView.FindName("SelectedNodeDetails");
        Assert.Single(details.Children.OfType<Expander>()).IsExpanded = true;
        Layout(view);
        Assert.Contains(Descendants(details).OfType<TextBlock>(), text => text.Text == "Eredeti megfigyelés");
        Assert.Contains(Descendants(details).OfType<TextBlock>(), text => text.Text == "Eredeti SQL-kapcsolat");
        NodeButton(suggestedGraph, "Bitmap Heap Scan").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(view);
        var suggestedDetails = Assert.Single(details.Children.OfType<Expander>());
        Assert.False(suggestedDetails.IsExpanded);
        suggestedDetails.IsExpanded = true;
        Layout(view);
        Assert.Contains(Descendants(details).OfType<TextBlock>(), text => text.Text == "Javasolt megfigyelés");
        Assert.Contains(Descendants(details).OfType<TextBlock>(), text => text.Text == "Javasolt SQL-kapcsolat");
        Assert.DoesNotContain(Descendants(details).OfType<TextBlock>(), text => text.Text == "Eredeti megfigyelés");
        SaveScreenshot(view, "node-findings.png");
    });

    [Theory]
    [InlineData("Seq Scan")]
    [InlineData("BitmapOr")]
    public Task FindingsKeepTheDefaultNodeGuideCompactAndExpandedDetailsScroll(string nodeType) => OnSta(() =>
    {
        var withFindings = ResultWithFindings(nodeType, "Megfigyelés", "SQL-kapcsolat");
        var withoutFindings = new CombinedAnalysisResult(new(new() { StatementIndex = 1 },
            new(1, new PlanNode { NodeType = nodeType, RelationName = "orders", ActualLoops = 1 })), [], []);
        var comparison = new SqlRewriteComparison(withFindings,
            new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" },
            withoutFindings.Pair.Plan, [], []);
        var view = new PlanComparisonView { Comparison = comparison, OriginalResult = withFindings, SuggestedResult = withoutFindings };
        Layout(view);
        view.FocusNode(withoutFindings, withoutFindings.Pair.Plan.Root);
        Layout(view);
        var panel = (Border)view.FindName("SelectedNodePanel");
        double basicHeight = panel.ActualHeight;

        view.FocusNode(withFindings, withFindings.Pair.Plan.Root);
        Layout(view);
        var details = (StackPanel)view.FindName("SelectedNodeDetails");
        var more = Assert.Single(details.Children.OfType<Expander>());
        Assert.False(more.IsExpanded);
        AssertGuide(details);
        Assert.InRange(panel.ActualHeight, basicHeight - 1, basicHeight + 1);
        SaveScreenshot(view, "compact-findings-" + nodeType.Replace(" ", "-") + ".png");

        more.IsExpanded = true;
        Layout(view);
        var scroll = (ScrollViewer)view.FindName("SelectedNodeScroll");
        Assert.Contains(Descendants(details).OfType<TextBlock>(), text => text.Text == "Megfigyelés");
        Assert.Contains(Descendants(details).OfType<TextBlock>(), text => text.Text == "SQL-kapcsolat");
        Assert.Single(Descendants(details).OfType<KnowledgeLinkButton>());
        Assert.True(scroll.ScrollableHeight > 0);
        Assert.True(panel.ActualHeight < 220);
        Assert.True(((PlanGraphView)view.FindName("OriginalGraph")).ActualHeight > 300);
        scroll.ScrollToEnd();
        Layout(view);
        Assert.True(scroll.VerticalOffset > 0);

        view.FocusNode(withoutFindings, withoutFindings.Pair.Plan.Root);
        Layout(view);
        Assert.False(Assert.Single(details.Children.OfType<Expander>()).IsExpanded);
        Assert.Equal(0, scroll.VerticalOffset);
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
    private static CombinedAnalysisResult ResultWithFindings(string nodeType, string title, string linkedTitle)
    {
        var node = new PlanNode { NodeType = nodeType, RelationName = "orders", ActualLoops = 1 };
        var finding = new PlanAnalysisFinding(node) { RuleId = "test-plan", PlanIndex = 1, Title = title, Description = "Mért megfigyelés", Recommendation = "Vizsgáld meg a feltételt." };
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, node)), [], [finding]);
        result.CombinedFindings.Add(new() { RuleId = "test-linked", Title = linkedTitle, Description = "SQL és terv együtt", Recommendation = "Ellenőrizd a szűrést.", RelatedPlanFinding = finding, SqlObservation = "Átalakítás az SQL-ben", PlanObservation = "Szűrés a tervben" });
        return result;
    }
    private static void AssertGuide(DependencyObject details)
    {
        var text = Descendants(details).OfType<TextBlock>().Select(block => block.Text).ToArray();
        Assert.Contains("Mit csinál?", text);
        Assert.Contains("Mikor jó?", text);
        Assert.Contains("Mikor lehet lassú?", text);
    }
    private static Expander RowHelp(PlanGraphView graph) => Assert.Single(Descendants((StackPanel)graph.FindName("Details")).OfType<Expander>().Where(expander => Equals(expander.Header, "Mit jelentenek itt a sorszámok?")));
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
