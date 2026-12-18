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
                _analysis.Publish(result, null, AnalysisSource.Offline);
                Plans.ShowOffline(result); Diagnostics.Show(result);
                PublishRewriteSuggestions(suggestions, offline: true);
                StatusMessage = Offline.Status;
                NavigationRequested?.Invoke(suggestions.Count > 0 ? "suggestions" : "plans");
            },
            () =>
            {
                if (_analysis.Source != AnalysisSource.Offline) return;
                Plans.ClearOffline(); Diagnostics.Clear();
                ClearOfflineSuggestions();
                StatusMessage = "Az offline bemenet megváltozott. Indíts új elemzést.";
                _analysis.Clear();
            });
        Offline.RecordAnalysis = (_, sql) => { _analysis.Sql = sql; return RecordCurrentAsync(); };
        _cancelOffline = Offline.Cancel;
    }

    private void ClearOfflineSuggestions()
    {
        if (SuggestionCards.Any(card => card.IsOffline)) PublishRewriteSuggestions([]);
    }
}
