using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class QueryPlansView : UserControl
{
    private QueryPlansViewModel? _viewModel;
    public QueryPlansView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (_viewModel is not null) _viewModel.NodeFocusRequested -= FocusNode;
            _viewModel = e.NewValue as QueryPlansViewModel;
            if (_viewModel is not null) _viewModel.NodeFocusRequested += FocusNode;
        };
        Loaded += (_, _) =>
        {
            if (_viewModel is { SelectedResult: { } result, SelectedNode: { } node }) FocusNode(result, node);
        };
    }
    private void FocusNode(CombinedAnalysisResult result, PlanNode node)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_viewModel?.HasComparison == true) ComparisonGraph.FocusNode(result, node);
            else if (ReferenceEquals(SingleGraph.Result?.Pair.Plan, result.Pair.Plan)) SingleGraph.FocusComparisonNodes([node]);
        }));
    }
}
