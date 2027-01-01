using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using Microsoft.Win32;

namespace SqlPlanVisualizer.Desktop.Views;

/// <summary>A tervnézet kijelölési kéréseit a gráfhoz, az exportot a fájlválasztóhoz továbbítja.</summary>
public partial class QueryPlansView : UserControl
{
    private QueryPlansViewModel? _viewModel;
    /// <summary>Nézetmodellcsere esetén átvezeti a kijelölési eseményeket az új tervnézetre.</summary>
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
    /// <summary>A WPF elrendezés elkészülte után a megfelelő egyes vagy összehasonlító gráfhoz irányítja a kijelölést.</summary>
    private void FocusNode(CombinedAnalysisResult result, PlanNode node)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_viewModel?.HasComparison == true) ComparisonGraph.FocusNode(result, node);
            else if (ReferenceEquals(SingleGraph.Result?.Pair.Plan, result.Pair.Plan)) SingleGraph.FocusComparisonNodes([node]);
        }));
    }

    /// <summary>A fájlválasztás előtt rögzíti az exportálandó tervet, majd a kiválasztott helyre menti.</summary>
    private async void SaveJson_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not QueryPlansViewModel vm || sender is not FrameworkElement { Tag: string target }) return;
        var export = vm.PrepareJsonExport(target == "suggested");
        if (export is null) return;
        var dialog = new SaveFileDialog
        {
            Title = "Végrehajtási terv mentése",
            Filter = "EXPLAIN JSON (*.json)|*.json",
            FileName = export.DefaultFileName,
            DefaultExt = ".json",
            AddExtension = true,
            CheckPathExists = true,
            OverwritePrompt = true
        };
        bool? accepted = Window.GetWindow(this) is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (accepted == true) await vm.SaveJsonAsync(export, dialog.FileName);
    }
}
