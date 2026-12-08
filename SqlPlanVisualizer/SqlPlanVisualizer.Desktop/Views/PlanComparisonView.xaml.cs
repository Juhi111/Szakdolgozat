using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class PlanComparisonView : UserControl
{
    public static readonly DependencyProperty ComparisonProperty = DependencyProperty.Register(nameof(Comparison), typeof(SqlRewriteComparison), typeof(PlanComparisonView), new PropertyMetadata(null));
    public SqlRewriteComparison? Comparison { get => (SqlRewriteComparison?)GetValue(ComparisonProperty); set => SetValue(ComparisonProperty, value); }
    public PlanComparisonView() => InitializeComponent();
    public void FocusNode(CombinedAnalysisResult result, PlanNode node)
    {
        ComparisonViews.SelectedItem = PlansViewTab;
        if (OriginalGraph.Result is { } before && ReferenceEquals(before.Pair.Plan, result.Pair.Plan))
        {
            OriginalGraph.FocusComparisonNodes([node]);
            ShowNodeComparison(OriginalGraph);
        }
        else if (SuggestedGraph.Result is { } after && ReferenceEquals(after.Pair.Plan, result.Pair.Plan))
        {
            SuggestedGraph.FocusComparisonNodes([node]);
            ShowNodeComparison(SuggestedGraph);
        }
    }
    private void Graph_PlanChanged(object? sender, EventArgs e)
    {
        if (NodeComparisonTitle is null)
            return;
        NodeComparisonPanel.Visibility = Visibility.Collapsed;
        SelectionEmptyState.Visibility = Visibility.Visible;
        SelectionEmptyState.Text = "Kattints egy műveletre valamelyik tervben. Itt megmutatjuk a hozzá tartozó adatokat és az eltéréseket.";
        NodeComparisonTitle.Text = "Kiválasztott művelet változása";
        NodeComparisonExplanation.Text = "Válassz egy műveletet a két terv valamelyikében.";
        NodeComparisonMetrics.Text = "";
    }
    private void HighlightedChanges_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (HighlightedChanges.SelectedItem is null || OriginalGraph is null || SuggestedGraph is null)
            return;
        OriginalGraph.FocusComparisonNodes([]);
        SuggestedGraph.FocusComparisonNodes([]);
        Graph_PlanChanged(sender, EventArgs.Empty);
        SelectionEmptyState.Text = "A kiválasztott műveletcsoportot megjelöltük a tervekben. A részletekhez kattints az egyik műveletre.";
    }
    private void Graph_NodeChosen(object? sender, EventArgs e)
    {
        if (sender is SqlPlanVisualizer.Desktop.Controls.PlanGraphView view) ShowNodeComparison(view);
    }
    private void ShowNodeComparison(SqlPlanVisualizer.Desktop.Controls.PlanGraphView view)
    {
        if (OriginalGraph.Result is null || SuggestedGraph.Result is null || view.SelectedNode is null)
            return;
        HighlightedChanges.SelectedItem = null;
        var comparison = SqlPlanVisualizer.Core.Visualization.PlanNodeComparison.Compare(OriginalGraph.Result.Pair.Plan.Root, SuggestedGraph.Result.Pair.Plan.Root, view.SelectedNode, ReferenceEquals(view, OriginalGraph));
        OriginalGraph.FocusComparisonNodes(comparison.Original);
        SuggestedGraph.FocusComparisonNodes(comparison.Suggested);
        NodeComparisonPanel.Visibility = Visibility.Visible;
        SelectionEmptyState.Visibility = Visibility.Collapsed;
        NodeComparisonTitle.Text = comparison.Title;
        NodeComparisonExplanation.Text = comparison.Explanation;
        NodeComparisonMetrics.Text = comparison.Metrics;
    }
    private void Story_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SqlPlanVisualizer.Core.Visualization.PlanChangeStory story })
            return;
        HighlightedChanges.SelectedItem = null;
        ComparisonViews.SelectedItem = PlansViewTab;
        OriginalGraph.UpdateLayout();
        SuggestedGraph.UpdateLayout();
        OriginalGraph.FocusComparisonNodes(story.OriginalNodes);
        SuggestedGraph.FocusComparisonNodes(story.SuggestedNodes);
        NodeComparisonPanel.Visibility = Visibility.Visible;
        SelectionEmptyState.Visibility = Visibility.Collapsed;
        NodeComparisonTitle.Text = story.Title;
        NodeComparisonExplanation.Text = $"Eredeti: {story.Before}\nJavasolt: {story.After}\nA kijelölés csoportokat mutat; egyedi adatokhoz kattints egy műveletre.";
        NodeComparisonMetrics.Text = "";

    }
}
