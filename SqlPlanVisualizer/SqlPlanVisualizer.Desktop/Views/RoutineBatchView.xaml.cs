using System.Windows;
using System.Windows.Controls;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class RoutineBatchView : UserControl
{
    public RoutineBatchView() => InitializeComponent();
    public event EventHandler? TestConnectionRequested;
    private void ConfigureTestConnection_Click(object sender, RoutedEventArgs e) => TestConnectionRequested?.Invoke(this, EventArgs.Empty);
}
