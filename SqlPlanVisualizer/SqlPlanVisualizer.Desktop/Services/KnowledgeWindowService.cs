using System.Windows;
using SqlPlanVisualizer.Desktop.Views;
namespace SqlPlanVisualizer.Desktop.Services;

public static class KnowledgeWindowService
{
    public static void Open(Window? owner, string? articleId = null)
    {
        var existing = Application.Current?.Windows.OfType<KnowledgeWindow>().FirstOrDefault();
        if (existing is not null)
        {
            if (articleId is not null)
                existing.ViewModel.OpenArticle(articleId);
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var window = new KnowledgeWindow(articleId);
        if (owner?.IsVisible == true)
            window.Owner = owner;
        window.Show();
    }
}
