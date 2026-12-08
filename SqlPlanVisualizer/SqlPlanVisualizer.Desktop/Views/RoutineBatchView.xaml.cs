using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class RoutineBatchView : UserControl
{
    public RoutineBatchView() => InitializeComponent();
    private void OpenMeasuredPlan_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is RoutineBatchViewModel model && sender is FrameworkElement { DataContext: QuickOptimizationSuggestionViewModel card })
            model.OpenMeasuredComparison(card.Comparison);
    }
}
