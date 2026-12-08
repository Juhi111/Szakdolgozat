using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    public OfflineAnalysisViewModel Offline { get; private set; } = null!;
    private void InitializeOfflineAnalysis()
    {
        Offline = new(_workflow, _textFileReader, _fileDialogService.SelectJsonFile, _fileDialogService.SelectSqlFile,
            result =>
            {
                SuspendLivePublication();
                _currentAnalysis = result; _currentSuggested = null; _currentComparison = null;
                _currentSql = null; _currentIsSqlOnly = false; _analysisSource = "offline"; _currentLabel = null;
                Plans.ShowOffline(result); Diagnostics.Show(result);
                NavigationRequested?.Invoke("plans");
            },
            () =>
            {
                if (_analysisSource != "offline") return;
                Plans.ClearOffline(); Diagnostics.Clear();
                _currentAnalysis = _currentSuggested = null; _currentComparison = null; _currentSql = null;
            });
        Offline.RecordAnalysis = (_, sql) => { _currentSql = sql; return RecordCurrentAsync(); };
        _cancelOffline = Offline.Cancel;
    }
}
