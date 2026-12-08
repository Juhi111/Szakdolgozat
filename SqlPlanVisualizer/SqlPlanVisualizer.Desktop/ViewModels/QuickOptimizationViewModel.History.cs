using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Infrastructure.FileSystem;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    public QuickHistoryViewModel History { get; private set; } = null!;
    private string? _currentLabel;
    private void InitializeHistory(QuickHistoryViewModel history)
    {
        History = history;
        ConfigureHistory(_ => throw new InvalidOperationException("Nincs beállítva PDF-mentési párbeszédablak."), _ => Task.FromResult(false));
        _recordCurrent = () => History.RecordAnalysisAsync(CaptureCurrent);
        RoutineBatch.RecordMeasurement = (_, label) => { _currentLabel = label; return RecordCurrentAsync(); };
    }

    public void ConfigureHistory(Func<AnalysisHistoryEntry, Task> export, Func<HistoryDeleteRequest, Task<bool>> confirmDelete) =>
        History.Configure(CaptureCurrent, OpenHistory, export, confirmDelete);

    public AnalysisHistoryEntry? CaptureCurrent(bool includeSources)
    {
        if (_currentAnalysis is null) return null;
        string label = _currentLabel ?? (_analysisSource switch
        {
            "routine" => _routineContext?.Routine.Signature ?? "Rutin elemzése",
            "batch" => "Rutin SELECT-jének mérése",
            "offline" => "Offline elemzés: " + _currentAnalysis.Pair.Plan.Origin?.FileName,
            "history" => "Újra megnyitott előzmény",
            _ => _currentIsSqlOnly ? "SQL-elemzés" : _currentComparison is not null ? "SQL-változatok összehasonlítása" : "Végrehajtási terv elemzése"
        });
        return HistorySnapshot.Capture(_currentAnalysis, _currentSql, includeSources, _currentComparison, label, _currentSuggested, _currentIsSqlOnly);
    }

    public void OpenHistory(AnalysisHistoryEntry entry)
    {
        var snapshot = HistorySnapshot.Restore(entry);
        SuspendLivePublication();
        Offline.Cancel();
        _currentAnalysis = snapshot.Analysis; _currentSuggested = snapshot.SuggestedAnalysis;
        _currentComparison = snapshot.Comparison; _currentSql = snapshot.SqlText;
        _currentIsSqlOnly = snapshot.IsSqlOnly; _analysisSource = "history"; _currentLabel = entry.Label;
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
