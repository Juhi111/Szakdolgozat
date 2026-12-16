using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    public OfflineAnalysisViewModel Offline { get; private set; } = null!;
    private void InitializeOfflineAnalysis()
    {
        Offline = new(_workflow, _textFileReader, _fileDialogService.SelectJsonFile, _fileDialogService.SelectSqlFile, _rewriteService,
            (result, suggestions) =>
            {
                SuspendLivePublication();
                _currentAnalysis = result; _currentSuggested = null; _currentComparison = null;
                _currentSql = null; _currentIsSqlOnly = false; _analysisSource = "offline"; _currentLabel = null;
                Plans.ShowOffline(result); Diagnostics.Show(result);
                PublishRewriteSuggestions(suggestions, offline: true);
                StatusMessage = Offline.Status;
                NavigationRequested?.Invoke(suggestions.Count > 0 ? "suggestions" : "plans");
            },
            () =>
            {
                if (_analysisSource != "offline") return;
                Plans.ClearOffline(); Diagnostics.Clear();
                ClearOfflineSuggestions();
                StatusMessage = "Az offline bemenet megváltozott. Indíts új elemzést.";
                _currentAnalysis = _currentSuggested = null; _currentComparison = null; _currentSql = null;
            });
        Offline.RecordAnalysis = (_, sql) => { _currentSql = sql; return RecordCurrentAsync(); };
        _cancelOffline = Offline.Cancel;
    }

    private void ClearOfflineSuggestions()
    {
        if (SuggestionCards.Any(card => card.IsOffline)) PublishRewriteSuggestions([]);
    }
}
