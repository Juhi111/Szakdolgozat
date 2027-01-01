using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private CancellationTokenSource? _routinePlanCancellation;

    private void CancelRoutinePlans() => _routinePlanCancellation?.Cancel();

    /// <summary>A már mért rutin-SELECT SQL/JSON adataiból nyit tervpárt; újabb kérés vagy forrásváltás kizárja a késői publikálást.</summary>
    private async Task OpenRoutinePlansAsync(RoutineSqlChange change, RoutineCaseTestReport result)
    {
        if (result.Execution is not { } execution || !_databaseSession.HasConfiguration) return;
        SuspendLivePublication();
        Offline.Cancel();
        using var cancellation = new CancellationTokenSource();
        _routinePlanCancellation = cancellation;
        int sqlVersion = _sqlVersion, navigation = _navigationRevision;
        long connectionVersion = _databaseSession.Version;
        var options = _databaseSession.GetConnectionDetails().Options.Copy();
        bool IsCurrent() => _routinePlanCancellation == cancellation && !cancellation.IsCancellationRequested &&
            sqlVersion == _sqlVersion && connectionVersion == _databaseSession.Version &&
            RoutineBatch.Items.Any(item => item.Report?.Cases.Contains(result) == true);
        try
        {
            var suggestion = change.Suggestion with { OriginalSql = result.OriginalSql, SuggestedSql = result.SuggestedSql };
            var comparison = await _planAnalysis.ReadComparisonAsync(suggestion, execution, options, cancellation.Token);
            if (!IsCurrent()) return;
            ViewComparison(comparison, AnalysisSource.Batch);
            StatusMessage = result.Name + " · A SELECT-ek korábban mért tervei.";
            if (navigation == _navigationRevision) NavigationRequested?.Invoke(Screen.Plans);
            await RecordCurrentAsync();
        }
        catch (Exception ex)
        {
            if (IsCurrent()) throw new InvalidOperationException(ex is FormatException or ArgumentException or InvalidOperationException ? ex.Message
                : "A mért tervek megnyitása nem sikerült. Indíts új mérést.", ex);
        }
        finally
        {
            if (_routinePlanCancellation == cancellation) _routinePlanCancellation = null;
        }
    }
}
