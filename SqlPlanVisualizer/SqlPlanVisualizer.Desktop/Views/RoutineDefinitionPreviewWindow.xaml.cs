using System.Windows;
using System.Windows.Input;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views;

/// <summary>A kiválasztott rutin változásösszegzését és teljes kiemelt definícióját jeleníti meg.</summary>
public partial class RoutineDefinitionPreviewWindow : Window
{
    public RoutineDefinitionPreviewWindow(RoutineOptimizationItemViewModel item)
    {
        InitializeComponent();
        DataContext = item;
    }
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        base.OnPreviewKeyDown(e);
    }
}
