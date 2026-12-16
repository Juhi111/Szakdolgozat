using System.Windows.Input;
using SqlPlanVisualizer.Core.Knowledge;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    // A főfülek és a bemeneti fülek sorrendje a WPF nézetnek felel meg.
    private static class Screen
    {
        public const int Input = 0, Results = 1, Plans = 2, Suggestions = 3, Details = 4, Knowledge = 5, Practice = 6, Routines = 7, Diagnostics = 8, Offline = 9, History = 10;
    }
    private static class InputSource
    {
        public const int Sql = 0, Routine = 2;
    }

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
            if (location.Screen == Screen.Input) InputSourceTabIndex = location.InputSource;
            if (location.Screen == Screen.Knowledge)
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
        Screen.Input => "SQL és rutin", Screen.Results => "Eredmények", Screen.Plans => "Tervek", Screen.Suggestions => "Javasolt SQL", Screen.Details => "Részletek",
        Screen.Knowledge => "Tudástár", Screen.Practice => "Gyakorlótér", Screen.Routines => "Rutinok", Screen.Diagnostics => "Diagnosztika", Screen.Offline => "Offline elemzés", Screen.History => "Előzmények",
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
