using CommunityToolkit.Mvvm.Input;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Knowledge;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private static class InputSource
    {
        public const int Sql = 0, Routine = 2;
    }

    private sealed record ScreenLocation(Screen Screen, int InputSource, string? ArticleId, string Search, string Category, string RuleFamily, string RuleApplication, bool OfflineRewritesOnly);
    private readonly Stack<ScreenLocation> _screenHistory = new();
    private bool _restoringScreen;
    public ICommand BackCommand { get; private set; } = null!;
    public bool CanGoBack => _screenHistory.Count > 0;
    public string BackToolTip => _screenHistory.TryPeek(out var location) ? "Vissza: " + ScreenName(location.Screen) : "Még nincs előző oldal.";

    private void InitializeNavigation() => BackCommand = new RelayCommand(GoBack, () => CanGoBack);

    // A SelectedScreen módosítása előtt fut, hogy az elhagyott oldal visszaállítható legyen.
    private void RecordScreenNavigation(Screen oldScreen, Screen newScreen)
    {
        if (_restoringScreen || oldScreen == newScreen) return;
        var location = new ScreenLocation(oldScreen, InputSourceTabIndex, Knowledge.SelectedArticle?.Id, Knowledge.Search, Knowledge.Category, Knowledge.RuleFamily, Knowledge.RuleApplication, Knowledge.OfflineRewritesOnly);
        if (!_screenHistory.TryPeek(out var previous) || previous != location) _screenHistory.Push(location);
        NotifyBackNavigation();
    }

    /// <summary>Visszaállítja az előző fület és a hozzá tartozó tudástári szűréseket új navigációs bejegyzés nélkül.</summary>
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
            SelectedScreen = location.Screen;
        }
        finally { _restoringScreen = false; NotifyBackNavigation(); }
    }

    /// <summary>Új munkaterülethez törli a korábbi visszalépési célokat.</summary>
    private void ResetNavigationHistory()
    {
        _screenHistory.Clear();
        NotifyBackNavigation();
    }

    /// <summary>Frissíti a Vissza gomb állapotát és az előző oldal nevét.</summary>
    private void NotifyBackNavigation()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(BackToolTip));
        (BackCommand as IRelayCommand)?.NotifyCanExecuteChanged();
    }

    private static string ScreenName(Screen screen) => screen switch
    {
        Screen.Input => "SQL és rutin",
        Screen.Results => "Eredmények",
        Screen.Plans => "Tervek",
        Screen.Suggestions => "Javasolt SQL",
        Screen.Details => "Részletek",
        Screen.Knowledge => "Tudástár",
        Screen.Practice => "Gyakorlótér",
        Screen.Routines => "Rutinok",
        Screen.Offline => "Offline elemzés",
        Screen.History => "Előzmények",
        _ => "előző oldal"
    };

}
