using System.Windows;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class SqlRewriteWindow : Window
{
    public SqlRewriteWindow(AnalysisSummaryViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        MeasurementTab.IsEnabled = ComparisonTab.IsEnabled = viewModel.IsOnline;
        Closed += (_, _) => viewModel.RewriteComparison?.Cancel();
    }
    private void Graph_PlanChanged(object? sender, EventArgs e)
    {
        if (NodeComparisonTitle is null)
            return;
        NodeComparisonPanel.Visibility = Visibility.Collapsed;
        SelectionViewTab.IsEnabled = false;
        if (ComparisonViews.SelectedItem == SelectionViewTab)
            ComparisonViews.SelectedItem = PlansViewTab;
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
        NodeComparisonExplanation.Text = "A kiválasztott kártya műveletcsoportját jelöltük meg. Egyedi összehasonlításhoz kattints egy csomópontra a fában.";
    }
    private void Graph_NodeChosen(object? sender, EventArgs e)
    {
        if (OriginalGraph.Result is null || SuggestedGraph.Result is null || sender is not SqlPlanVisualizer.Desktop.Controls.PlanGraphView view || view.SelectedNode is null)
            return;
        HighlightedChanges.SelectedItem = null;
        var comparison = SqlPlanVisualizer.Core.Visualization.PlanNodeComparison.Compare(OriginalGraph.Result.Pair.Plan.Root, SuggestedGraph.Result.Pair.Plan.Root, view.SelectedNode, ReferenceEquals(view, OriginalGraph));
        OriginalGraph.FocusComparisonNodes(comparison.Original);
        SuggestedGraph.FocusComparisonNodes(comparison.Suggested);
        NodeComparisonPanel.Visibility = Visibility.Visible;
        SelectionViewTab.IsEnabled = true;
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
        SelectionViewTab.IsEnabled = true;
        NodeComparisonTitle.Text = story.Title;
        NodeComparisonExplanation.Text = $"Eredeti: {story.Before}\nJavasolt: {story.After}\nA kijelölés csoportokat mutat; egyedi adatokhoz kattints egy műveletre.";
        NodeComparisonMetrics.Text = "";

    }
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
