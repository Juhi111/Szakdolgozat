using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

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
            // Ezek a SELECT-méréskor elmentett tervek; megnyitásuk nem futtat SQL-t.
            var originalSql = await _workflow.AnalyzeSqlAsync(result.OriginalSql, CancellationToken.None);
            var suggestedSql = await _workflow.AnalyzeSqlAsync(result.SuggestedSql, CancellationToken.None);
            if (!originalSql.Summary.IsSuccess || originalSql.Summary.Statements.Count != 1 ||
                !suggestedSql.Summary.IsSuccess || suggestedSql.Summary.Statements.Count != 1)
                throw new InvalidOperationException("A mentett mérés SQL-je nem olvasható. Indíts új mérést.");
            PlanOrigin Origin(string sql, int index) => new()
            {
                Source = PlanSourceKind.Database,
                Mode = PlanCaptureMode.Actual,
                CapturedAt = execution.CapturedAt,
                SqlText = sql,
                DocumentHash = PlanOriginMatcher.HashDocument(sql),
                StatementIndex = index,
                Host = options.Host,
                Port = options.Port,
                Database = options.Database,
                Schema = options.Schema,
                Username = options.Username
            };
            var originalPlans = _workflow.ParsePlans(execution.OriginalPlanJson, Origin(result.OriginalSql, originalSql.Summary.Statements[0].StatementIndex));
            var suggestedPlans = _workflow.ParsePlans(execution.SuggestedPlanJson, Origin(result.SuggestedSql, suggestedSql.Summary.Statements[0].StatementIndex));
            if (originalPlans.Count != 1 || suggestedPlans.Count != 1)
                throw new InvalidOperationException("A méréshez nem található mindkét végrehajtási terv. Indíts új mérést.");
            var originalFindings = await _workflow.AnalyzePlansAsync(originalPlans, CancellationToken.None);
            var suggestedFindings = await _workflow.AnalyzePlansAsync(suggestedPlans, CancellationToken.None);
            if (!IsCurrent()) return;
            var original = _workflow.Combine(new(originalSql.Summary.Statements[0], originalPlans[0]), originalSql.Findings, originalFindings);
            var suggestion = change.Suggestion with { OriginalSql = result.OriginalSql, SuggestedSql = result.SuggestedSql };
            ViewComparison(new(original, suggestion, suggestedPlans[0], suggestedSql.Findings, suggestedFindings, suggestedSql.Summary.Statements[0]) { Execution = execution }, AnalysisSource.Batch);
            StatusMessage = result.Name + " · A SELECT-ek korábban mért tervei.";
            NavigationRequested?.Invoke("plans");
            await RecordCurrentAsync();
        }
        catch (Exception ex)
        {
            if (IsCurrent()) throw new InvalidOperationException(ex is FormatException or ArgumentException or InvalidOperationException ? ex.Message
                : "A mért tervek megnyitása nem sikerült. Indíts új mérést.", ex);
        }
    }
}
