using System.Windows;
using SqlPlanVisualizer.Desktop.Views;
namespace SqlPlanVisualizer.Desktop.Services;
public static class PracticeWindowService
{
    public static void Open(Window? owner)
    {
        var existing = Application.Current?.Windows.OfType<PracticeWindow>().FirstOrDefault();
        if (existing is not null)
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var window = new PracticeWindow();
        if (owner?.IsVisible == true)
            window.Owner = owner;
        window.Show();
    }
}
