using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Visualization;
using SqlPlanVisualizer.Desktop.Controls;

namespace SqlPlanVisualizer.Desktop.Views;

/// <summary>Két tervet és strukturális változásaikat jeleníti meg; a kijelölt művelet saját magyarázatát mutatja.</summary>
public partial class PlanComparisonView : UserControl
{
    public static readonly DependencyProperty ComparisonProperty = DependencyProperty.Register(nameof(Comparison), typeof(SqlRewriteComparison), typeof(PlanComparisonView), new PropertyMetadata(null, ResultsChanged));
    public static readonly DependencyProperty OriginalResultProperty = DependencyProperty.Register(nameof(OriginalResult), typeof(CombinedAnalysisResult), typeof(PlanComparisonView), new PropertyMetadata(null, ResultsChanged));
    public static readonly DependencyProperty SuggestedResultProperty = DependencyProperty.Register(nameof(SuggestedResult), typeof(CombinedAnalysisResult), typeof(PlanComparisonView), new PropertyMetadata(null, ResultsChanged));
    public SqlRewriteComparison? Comparison { get => (SqlRewriteComparison?)GetValue(ComparisonProperty); set => SetValue(ComparisonProperty, value); }
    public CombinedAnalysisResult? OriginalResult { get => (CombinedAnalysisResult?)GetValue(OriginalResultProperty); set => SetValue(OriginalResultProperty, value); }
    public CombinedAnalysisResult? SuggestedResult { get => (CombinedAnalysisResult?)GetValue(SuggestedResultProperty); set => SetValue(SuggestedResultProperty, value); }
    private static readonly DependencyPropertyKey PresentationPropertyKey = DependencyProperty.RegisterReadOnly(nameof(Presentation),
        typeof(PlanComparisonPresentation), typeof(PlanComparisonView), new PropertyMetadata(null));
    public static readonly DependencyProperty PresentationProperty = PresentationPropertyKey.DependencyProperty;
    public PlanComparisonPresentation? Presentation => (PlanComparisonPresentation?)GetValue(PresentationProperty);
    private SqlRewriteComparison? _presentedComparison;
    public PlanComparisonView() => InitializeComponent();
    private static void ResultsChanged(DependencyObject target, DependencyPropertyChangedEventArgs _) => ((PlanComparisonView)target).RefreshResults();
    /// <summary>Összetartozó tervpárból készít megjelenítési modellt; kötésfrissítés közben nem használ régi összehasonlítást.</summary>
    private void RefreshResults()
    {
        if (OriginalGraph is null || SuggestedGraph is null) return;
        if (!ReferenceEquals(_presentedComparison, Comparison))
        {
            _presentedComparison = Comparison;
            SetValue(PresentationPropertyKey, Comparison is null ? null : new PlanComparisonPresentation(Comparison));
        }
        // Megőrizzük a teljes elemzési eredményt, az SQL-t és a tervet összekötő találatokkal együtt.
        // A kötések frissítése közben nem jelenhet meg a korábbi összehasonlítás eredménye.
        OriginalGraph.Result = Comparison is null ? null : OriginalResult is { } original && ReferenceEquals(original.Pair.Plan, Comparison.ComparisonOriginalPlan)
            ? original : Comparison.OriginalVisualization;
        SuggestedGraph.Result = Comparison is null ? null : SuggestedResult is { } suggested && ReferenceEquals(suggested.Pair.Plan, Comparison.SuggestedPlan)
            ? suggested : Comparison.SuggestedVisualization;
    }
    /// <summary>A kért eredmény saját gráfjában nyitja meg a csomópontot és annak magyarázatát.</summary>
    public void FocusNode(CombinedAnalysisResult result, PlanNode node)
    {
        ComparisonViews.SelectedItem = PlansViewTab;
        if (OriginalGraph.Result is { } before && ReferenceEquals(before.Pair.Plan, result.Pair.Plan))
        {
            OriginalGraph.FocusComparisonNodes([node]);
            ShowNodeSummary(OriginalGraph);
        }
        else if (SuggestedGraph.Result is { } after && ReferenceEquals(after.Pair.Plan, result.Pair.Plan))
        {
            SuggestedGraph.FocusComparisonNodes([node]);
            ShowNodeSummary(SuggestedGraph);
        }
    }
    /// <summary>Tervcsere esetén eltávolítja a korábbi kijelöléshez tartozó összegzést.</summary>
    private void Graph_PlanChanged(object? sender, EventArgs e)
    {
        if (SelectedNodePanel is null) return;
        SelectedNodePanel.Visibility = Visibility.Collapsed;
        SelectedNodeTitle.Text = "";
        SelectedNodeDetails.Children.Clear();
    }
    /// <summary>Változáscsoport választásakor törli az egyedi csomópontkiemelést és annak részletpaneljét.</summary>
    private void HighlightedChanges_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HighlightedChanges.SelectedItem is null || OriginalGraph is null || SuggestedGraph is null) return;
        OriginalGraph.FocusComparisonNodes([]);
        SuggestedGraph.FocusComparisonNodes([]);
        Graph_PlanChanged(sender, EventArgs.Empty);
    }
    private void Graph_NodeChosen(object? sender, EventArgs e)
    {
        if (sender is PlanGraphView view) ShowNodeSummary(view);
    }
    /// <summary>A kattintott gráf kijelölt műveletét magyarázza a közös, tömör részletpanelben.</summary>
    private void ShowNodeSummary(PlanGraphView view)
    {
        if (view.Result is null || view.SelectedNode is not { } node) return;
        HighlightedChanges.SelectedItem = null;
        // Kattintáskor csak a kijelölt csomópont magyarázatát mutatjuk; a másik tervben nem keresünk feltételezett párt.
        OriginalGraph.FocusComparisonNodes([]);
        SuggestedGraph.FocusComparisonNodes([]);
        string side = ReferenceEquals(view, OriginalGraph) ? "Eredeti terv" : "Javasolt terv";
        SelectedNodeTitle.Text = side + " • " + node.NodeType + (node.RelationName is { } relation ? " • " + relation : "");
        PlanNodeDetailsBuilder.Fill(SelectedNodeDetails, view.Result, node, compact: true);
        SelectedNodeScroll.ScrollToTop();
        SelectedNodePanel.Visibility = Visibility.Visible;
    }
    /// <summary>A változásleírásban szereplő tényleges csomópontokat emeli ki a megfelelő tervoldalon.</summary>
    private void Story_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PlanChangeStory story }) return;
        HighlightedChanges.SelectedItem = null;
        ComparisonViews.SelectedItem = PlansViewTab;
        OriginalGraph.UpdateLayout();
        SuggestedGraph.UpdateLayout();
        OriginalGraph.FocusComparisonNodes(story.OriginalNodes);
        SuggestedGraph.FocusComparisonNodes(story.SuggestedNodes);
        Graph_PlanChanged(sender, EventArgs.Empty);
    }
}
