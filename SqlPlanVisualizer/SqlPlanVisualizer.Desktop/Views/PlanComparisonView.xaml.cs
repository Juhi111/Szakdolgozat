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
        SelectionDetails.IsExpanded = false;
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
        string before = string.Join(" + ", comparison.Original.Select(n => n.NodeType).Distinct());
        string after = string.Join(" + ", comparison.Suggested.Select(n => n.NodeType).Distinct());
        NodeComparisonTitle.Text = "Kijelölt művelet: " + (before.Length == 0 ? "—" : before) + " → " + (after.Length == 0 ? "—" : after);
        NodeComparisonExplanation.Text = ExplainSelection(comparison);
        NodeComparisonMetrics.Text = comparison.Metrics;
    }
    private static string ExplainSelection(SqlPlanVisualizer.Core.Visualization.NodeComparisonSelection selection)
    {
        if (selection.Original.Count == 1 && selection.Suggested.Count == 1)
        {
            var before = selection.Original[0];
            var after = selection.Suggested[0];
            string text = SqlPlanVisualizer.Core.Visualization.PlanOperatorGuide.Describe(after.NodeType);
            if (before.ActualLoops is > 0 && after.ActualLoops is >= 0 && before.ActualLoops != after.ActualLoops)
                text += after.ActualLoops < before.ActualLoops ? " A javasolt tervben kevesebbszer futott le ez a lépés." : " A javasolt tervben többször futott le ez a lépés.";
            return text;
        }
        return selection.Suggested.Count == 0 ? "Az új tervben ez a művelet nem található meg ugyanebben a formában. A feladatát más lépések is átvehették."
            : "A kiemelt műveletek ugyanahhoz a táblához vagy feladathoz kapcsolódnak. A számokat lenyitva külön-külön is megnézheted őket.";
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
        NodeComparisonTitle.Text = story.Title;
        NodeComparisonExplanation.Text = $"Eredeti: {story.Before}\nJavasolt: {story.After}\n{story.Benefit}";
        NodeComparisonMetrics.Text = "";

    }
}
