using SqlPlanVisualizer.Desktop.ViewModels;
using System.Windows;
using System.Windows.Controls;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class QuickHistoryView : UserControl
{
    public event EventHandler? SettingsRequested;
    public QuickHistoryView() => InitializeComponent();
    private async void View_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is QuickHistoryViewModel model) await model.LoadAsync();
    }
    private void Settings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
