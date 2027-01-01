using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    public OfflineAnalysisViewModel Offline { get; private set; } = null!;
    /// <summary>Az offline eredmény publikálását és érvénytelenítését beköti a fő nézetekhez és az előzménymentéshez.</summary>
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
                NavigationRequested?.Invoke(suggestions.Count > 0 ? Screen.Suggestions : Screen.Plans);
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
    }

    /// <summary>Forrásváltáskor eltávolítja az offline kártyákat, hogy ne keveredjenek élő mérésekkel.</summary>
    private void ClearOfflineSuggestions()
    {
        if (SuggestionCards.Any(card => card.IsOffline)) PublishRewriteSuggestions([]);
    }
}
