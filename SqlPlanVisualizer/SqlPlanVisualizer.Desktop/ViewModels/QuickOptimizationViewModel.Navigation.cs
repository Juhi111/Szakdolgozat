using System.Windows.Input;
using SqlPlanVisualizer.Core.Knowledge;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private sealed record ScreenLocation(int Screen, int InputSource, string? ArticleId, string Search, string Category, string RuleFamily, string RuleApplication, bool OfflineRewritesOnly);
    private readonly Stack<ScreenLocation> _screenHistory = new();
    private bool _restoringScreen;
    public ICommand BackCommand { get; private set; } = null!;
    public bool CanGoBack => _screenHistory.Count > 0;
    public string BackToolTip => _screenHistory.TryPeek(out var location) ? "Vissza: " + ScreenName(location.Screen) : "Még nincs előző oldal.";

    private void InitializeNavigation() => BackCommand = new ScreenBackCommand(() => CanGoBack, GoBack);

    // A SelectedTabIndex módosítása előtt fut, hogy az elhagyott oldal visszaállítható legyen.
    private void RecordScreenNavigation(int oldIndex, int newIndex)
    {
        if (_restoringScreen || oldIndex == newIndex || oldIndex < 0 || newIndex < 0) return;
        var location = new ScreenLocation(oldIndex, InputSourceTabIndex, Knowledge.SelectedArticle?.Id, Knowledge.Search, Knowledge.Category, Knowledge.RuleFamily, Knowledge.RuleApplication, Knowledge.OfflineRewritesOnly);
        if (!_screenHistory.TryPeek(out var previous) || previous != location) _screenHistory.Push(location);
        NotifyBackNavigation();
    }

    public void GoBack()
    {
        if (!_screenHistory.TryPop(out var location)) return;
        _restoringScreen = true;
        try
        {
            if (location.Screen == 0) InputSourceTabIndex = location.InputSource;
            if (location.Screen == 5)
            {
                Knowledge.Search = location.Search;
                Knowledge.Category = location.Category;
                Knowledge.RuleFamily = location.RuleFamily;
                Knowledge.RuleApplication = location.RuleApplication;
                Knowledge.OfflineRewritesOnly = location.OfflineRewritesOnly;
                Knowledge.SelectedArticle = location.ArticleId is { } id ? SqlKnowledgeCatalog.Find(id) : null;
            }
            SelectedTabIndex = location.Screen;
        }
        finally { _restoringScreen = false; NotifyBackNavigation(); }
    }

    private void ResetNavigationHistory()
    {
        _screenHistory.Clear();
        NotifyBackNavigation();
    }

    private void NotifyBackNavigation()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(BackToolTip));
        (BackCommand as ScreenBackCommand)?.Notify();
    }

    private static string ScreenName(int index) => index switch
    {
        0 => "SQL és rutin", 1 => "Eredmények", 2 => "Tervek", 3 => "Javasolt SQL", 4 => "Részletek",
        5 => "Tudástár", 6 => "Gyakorlótér", 7 => "Rutinok", 8 => "Diagnosztika", 9 => "Offline elemzés", 10 => "Előzmények",
        _ => "előző oldal"
    };

    private sealed class ScreenBackCommand(Func<bool> canExecute, Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => canExecute();
        public void Execute(object? parameter) { if (CanExecute(parameter)) execute(); }
        public void Notify() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
