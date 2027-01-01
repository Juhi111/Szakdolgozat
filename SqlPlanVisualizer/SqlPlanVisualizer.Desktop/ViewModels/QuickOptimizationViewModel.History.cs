using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Infrastructure.FileSystem;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    public QuickHistoryViewModel History { get; private set; } = null!;
    /// <summary>A mentési műveleteket a fő munkaterület pillanatképéhez kapcsolja; az ablak később adja meg a párbeszédeket.</summary>
    private void InitializeHistory(QuickHistoryViewModel history)
    {
        History = history;
        ConfigureHistory(_ => throw new InvalidOperationException("Nincs beállítva PDF-mentési párbeszédablak."), _ => Task.FromResult(false));
    }

    public void ConfigureHistory(Func<AnalysisHistoryEntry, Task> export, Func<HistoryDeleteRequest, Task<bool>> confirmDelete) =>
        History.Configure(CaptureCurrent, OpenHistory, export, confirmDelete);

    public AnalysisHistoryEntry? CaptureCurrent(bool includeSources) => _analysis.Capture(includeSources);

    /// <summary>A mentett adatokat visszaállítja a nézetekbe; adatbázis-kérés és a szerkesztő átírása nélkül.</summary>
    public void OpenHistory(AnalysisHistoryEntry entry)
    {
        var snapshot = HistorySnapshot.Restore(entry);
        SuspendLivePublication();
        Offline.Cancel();
        ClearOfflineSuggestions();
        _analysis.Publish(snapshot.Analysis, snapshot.SqlText, AnalysisSource.History, snapshot.IsSqlOnly,
            snapshot.Comparison, snapshot.SuggestedAnalysis, entry.Label);
        if (snapshot.IsSqlOnly)
        {
            Plans.Clear();
            Diagnostics.Show(snapshot.Analysis);
            NavigationRequested?.Invoke(Screen.Details);
        }
        else
        {
            Plans.ShowHistory(snapshot.Analysis, snapshot.Comparison, snapshot.SuggestedAnalysis);
            Diagnostics.Show(snapshot.Analysis, snapshot.SuggestedAnalysis);
            NavigationRequested?.Invoke(Screen.Plans);
        }
        StatusMessage = "Az előzmény megnyílt a mentett adatokból. Az SQL-szerkesztő tartalma megmaradt.";
    }
}
