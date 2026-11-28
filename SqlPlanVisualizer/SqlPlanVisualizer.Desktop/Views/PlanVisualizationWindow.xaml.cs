using System.Windows;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Desktop.Views;
public partial class PlanVisualizationWindow : Window
{
    public PlanVisualizationWindow(CombinedAnalysisResult result, string? sql)
    {
        InitializeComponent();
        SqlSource.Text = sql ?? "Az SQL-forrás nem érhető el.";
        Explorer.Result = result;
    }
}
