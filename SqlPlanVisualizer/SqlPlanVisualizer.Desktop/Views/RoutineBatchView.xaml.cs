using System.Windows;
using System.Windows.Controls;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Desktop.Views;

/// <summary>A háromlépéses rutinmunkamenetet jeleníti meg és külön ablakban nyitja a teljes definíció előnézetét.</summary>
public partial class RoutineBatchView : UserControl
{
    private RoutineDefinitionPreviewWindow? _preview;
    private bool _openingPreview;
    public RoutineBatchView() => InitializeComponent();

    /// <summary>Előkészíti a kiemelt definíciót, majd csak változatlan munkamenethez nyitja vagy aktiválja az előnézetablakot.</summary>
    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (_openingPreview || sender is not FrameworkElement { DataContext: RoutineOptimizationItemViewModel item }
            || DataContext is not RoutineBatchViewModel workspace || !item.CanPreview) return;
        var owner = Window.GetWindow(this);
        if (owner is null || !owner.IsVisible) return;
        _openingPreview = true;
        try
        {
            await item.PrepareDefinitionDisplayAsync();
            if (!owner.IsVisible || !ReferenceEquals(Window.GetWindow(this), owner) || !ReferenceEquals(DataContext, workspace) || !workspace.Items.Contains(item) || !item.CanPreview) return;
            if (_preview is null)
            {
                _preview = new(item) { Owner = owner };
                _preview.Closed += (_, _) => _preview = null;
                _preview.Show();
            }
            else _preview.DataContext = item;
            if (_preview.WindowState == WindowState.Minimized) _preview.WindowState = WindowState.Normal;
            _preview.Activate();
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.Preview", ex);
            if (owner.IsVisible) MessageBox.Show(owner, "A rutin előnézetét nem sikerült megnyitni.", "Rutin előnézete", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _openingPreview = false; }
    }
}
