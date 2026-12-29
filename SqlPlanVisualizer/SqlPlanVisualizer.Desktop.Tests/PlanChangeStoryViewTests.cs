using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
    public Task HighlightedCardsOverrideSelectionAndRestoreTheirNormalBorders() => OnSta(() =>
    {
        var child = new PlanNode { NodeType = "Seq Scan" };
        var root = new PlanNode { NodeType = "Sort", Children = [child] };
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, root)), [], []);
        var graph = new PlanGraphView { Result = result, ShowDetails = false,
            CounterpartRoot = new PlanNode { NodeType = "Hash", Children = [new() { NodeType = "Seq Scan" }] } };
        Layout(graph);
        var cards = ((Canvas)graph.FindName("GraphCanvas")).Children.OfType<Border>().ToArray();
        var rootCard = cards.Single(card => Descendants(card).OfType<TextBlock>().Any(text => text.Text == "Sort"));
        var childCard = cards.Single(card => Descendants(card).OfType<TextBlock>().Any(text => text.Text == "Seq Scan"));
        graph.SelectedNode = child;
        Assert.Equal(Color.FromRgb(136, 84, 192), ((SolidColorBrush)rootCard.BorderBrush).Color);
        graph.FocusGroup = PlanStructureComparison.Key(root);
        Assert.Equal(Colors.DarkGoldenrod, ((SolidColorBrush)rootCard.BorderBrush).Color);
        graph.FocusComparisonNodes([child]);
        Assert.All(cards, card => Assert.Equal(new Thickness(4), card.BorderThickness));
        Assert.Equal(Colors.DarkGoldenrod, ((SolidColorBrush)childCard.BorderBrush).Color);
        graph.FocusGroup = null;
        graph.FocusComparisonNodes([]);
        Assert.All(cards, card => Assert.Equal(new Thickness(2), card.BorderThickness));
        Assert.Equal(Color.FromRgb(136, 84, 192), ((SolidColorBrush)rootCard.BorderBrush).Color);
        Assert.Equal(Color.FromRgb(0, 139, 145), ((SolidColorBrush)childCard.BorderBrush).Color);
    });

    [Fact]
    public Task RepeatedComparisonFocusRevealsACollapsedTarget() => OnSta(() =>
    {
        var child = new PlanNode { NodeType = "Seq Scan" };
        var root = new PlanNode { NodeType = "Sort", Children = [child] };
        var result = new CombinedAnalysisResult(new(new() { StatementIndex = 1 }, new(1, root)), [], []);
        var graph = new PlanGraphView { Result = result, ShowDetails = false };
        Layout(graph);
        graph.FocusComparisonNodes([child]);
        Descendants(graph).OfType<Button>().Single(button => button.Content is string text && text.Contains("Ágak összecsukása"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Single(((Canvas)graph.FindName("GraphCanvas")).Children.OfType<Border>());
        graph.FocusComparisonNodes([child]);
        Assert.Equal(2, ((Canvas)graph.FindName("GraphCanvas")).Children.OfType<Border>().Count());
        Assert.Same(child, graph.SelectedNode);
    });

    [Fact]
    public Task StoryButtonsFocusBothPlansAndDetailsStartHidden() => OnSta(() =>
    {
        var a = new PlanNode { NodeType = "Nested Loop", Children = [new() { NodeType = "Seq Scan", RelationName = "orders" }, new() { NodeType = "Index Scan", RelationName = "customers" }] };
        var b = new PlanNode { NodeType = "Hash Join", Children = [new() { NodeType = "Bitmap Heap Scan", RelationName = "orders" }, new() { NodeType = "Seq Scan", RelationName = "customers" }] };
        var result = new CombinedAnalysisResult(new(new()
        {
            StatementIndex = 1
        }, new(1, a)), [], []);
        var suggestion = new SqlRewriteSuggestion { RuleId = "test", Title = "Test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 1", Explanation = "", Preconditions = "" };
        var comparison = new SqlRewriteComparison(result, suggestion, new(1, b), [], [], new() { StatementIndex = 1 });
        var vm = new QueryPlansViewModel();
        vm.ShowComparison(comparison);
        var root = new QueryPlansView { DataContext = vm };
        var view = (PlanComparisonView)root.FindName("ComparisonGraph");
        Layout(root, 1400, 950);
        var details = (Border)view.FindName("SelectedNodePanel");
        Assert.Equal(Visibility.Collapsed, details.Visibility);
        var views = (TabControl)view.FindName("ComparisonViews");
        Assert.Equal(2, views.Items.Count);
        Assert.Empty(Descendants((DependencyObject)((TabItem)view.FindName("PlansViewTab")).Content).OfType<ScrollViewer>().Where(scroll => Descendants(scroll).OfType<PlanGraphView>().Any()));
        views.SelectedItem = view.FindName("ChangesViewTab");
        Layout(root, 1400, 950);
        var buttons = Descendants(root).OfType<Button>().Where(x => x.Content as string == "Mutasd a tervekben").ToArray();
        Assert.Equal(3, buttons.Length);
        var originalGraph = (PlanGraphView)view.FindName("OriginalGraph");
        var suggestedGraph = (PlanGraphView)view.FindName("SuggestedGraph");
        foreach (var button in buttons)
        {
            var story = Assert.IsType<PlanChangeStory>(button.DataContext);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(root, 1400, 950);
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
        var originalCards = ((Canvas)originalGraph.FindName("GraphCanvas")).Children.OfType<Border>().ToArray();
        var suggestedCards = ((Canvas)suggestedGraph.FindName("GraphCanvas")).Children.OfType<Border>().ToArray();
        Descendants(originalCards[0]).OfType<Button>().Single(button => button.Content is StackPanel)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(originalCards, ((Canvas)originalGraph.FindName("GraphCanvas")).Children.OfType<Border>());
        Assert.Equal(suggestedCards, ((Canvas)suggestedGraph.FindName("GraphCanvas")).Children.OfType<Border>());
        Assert.Empty(((StackPanel)originalGraph.FindName("Details")).Children);
        originalGraph.ShowDetails = true;
        Assert.NotEmpty(((StackPanel)originalGraph.FindName("Details")).Children);
        originalGraph.ShowDetails = false;
        Assert.Empty(((StackPanel)originalGraph.FindName("Details")).Children);
        Assert.Null(((PlanGraphView)root.FindName("SingleGraph")).Result);
        SaveSnapshot(root, "comparison-stories", Brushes.Transparent, "knowledge");
        views.SelectedItem = view.FindName("ChangesViewTab");
        Layout(root, 1400, 950);
        ((ScrollViewer)view.FindName("ChangesScroll")).ScrollToTop();
        Layout(root, 1400, 950);
        SaveSnapshot(root, "comparison-cards", Brushes.Transparent, "knowledge");
        vm.ShowAnalysis(result);
        Layout(root, 1400, 950);
        Assert.Same(result, ((PlanGraphView)root.FindName("SingleGraph")).Result);
        vm.Clear();
        Layout(root, 1400, 950);
        Assert.Null(originalGraph.Result);
        Assert.Null(suggestedGraph.Result);
        Assert.Equal(Visibility.Collapsed, details.Visibility);
    });
}
