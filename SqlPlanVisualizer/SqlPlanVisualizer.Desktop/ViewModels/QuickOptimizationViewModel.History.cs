using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Infrastructure.FileSystem;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    public QuickHistoryViewModel History { get; private set; } = null!;
    private void InitializeHistory(QuickHistoryViewModel history)
    {
        History = history;
        ConfigureHistory(_ => throw new InvalidOperationException("Nincs beállítva PDF-mentési párbeszédablak."), _ => Task.FromResult(false));
        _recordCurrent = () => History.RecordAnalysisAsync(CaptureCurrent);
    }

    public void ConfigureHistory(Func<AnalysisHistoryEntry, Task> export, Func<HistoryDeleteRequest, Task<bool>> confirmDelete) =>
        History.Configure(CaptureCurrent, OpenHistory, export, confirmDelete);

    public AnalysisHistoryEntry? CaptureCurrent(bool includeSources) => _analysis.Capture(includeSources);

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
            NavigationRequested?.Invoke("diagnostics");
        }
        else
        {
            Plans.ShowHistory(snapshot.Analysis, snapshot.Comparison, snapshot.SuggestedAnalysis);
            Diagnostics.Show(snapshot.Analysis, snapshot.SuggestedAnalysis);
            NavigationRequested?.Invoke("plans");
        }
        StatusMessage = "Az előzmény megnyílt a mentett adatokból. Az SQL-szerkesztő tartalma megmaradt.";
    }
}
