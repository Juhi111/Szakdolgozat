using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private async Task OpenRoutinePlansAsync(RoutineSqlChange change, RoutineCaseTestReport result)
    {
        if (result.Execution is not { } execution || !_databaseSession.HasConfiguration) return;
        long connectionVersion = _databaseSession.Version;
        var options = _databaseSession.GetConnectionDetails().Options.Copy();
        bool IsCurrent() => connectionVersion == _databaseSession.Version &&
            RoutineBatch.Items.Any(item => item.Report?.Cases.Contains(result) == true);
        try
        {
            var suggestion = change.Suggestion with { OriginalSql = result.OriginalSql, SuggestedSql = result.SuggestedSql };
            var comparison = await _planAnalysis.ReadComparisonAsync(suggestion, execution, options);
            if (!IsCurrent()) return;
            ViewComparison(comparison, AnalysisSource.Batch);
            StatusMessage = result.Name + " · A SELECT-ek korábban mért tervei.";
            NavigationRequested?.Invoke(Screen.Plans);
            await RecordCurrentAsync();
        }
        catch (Exception ex)
        {
            if (IsCurrent()) throw new InvalidOperationException(ex is FormatException or ArgumentException or InvalidOperationException ? ex.Message
                : "A mért tervek megnyitása nem sikerült. Indíts új mérést.", ex);
        }
    }
}
