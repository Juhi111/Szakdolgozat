using System.Windows;
using SqlPlanVisualizer.Core.Practice;

namespace SqlPlanVisualizer.Desktop.Views;

public partial class PracticeWindow : Window
{
    public PracticeSession Session => Practice.Session;
    public PracticeView PracticeContent => Practice;
    public PracticeWindow()
    {
        InitializeComponent();
        Closing += (_, e) => e.Cancel = !Practice.ConfirmClose();
    }
}
