using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az SQL és a terv közös elemzését állítja össze; felületi állapotot és navigációt nem kezel.</summary>
public sealed class ExecutionPlanAnalysisService(IAnalysisWorkflowService workflow, IDatabaseExplainService explain)
{
    /// <summary>Egy SELECT mért tervét kéri le, majd összekapcsolja az SQL-, terv- és katalógusmegfigyeléseket.</summary>
    public async Task<CombinedAnalysisResult> FetchActualAsync(string sql, DatabaseConnectionOptions options, string password, CancellationToken token)
    {
        var source = options.Copy();
        new ExplainQueryValidator().Validate(sql);
        var analysis = await AnalyzeSingleAsync(sql, token);
        string json = await explain.GetActualPlanAsync(source, password, sql, token);
        var result = await AnalyzePlanAsync(analysis, json,
            PlanOrigin.FromDatabase(source, sql, analysis.Summary.Statements[0].StatementIndex, PlanCaptureMode.Actual, DateTimeOffset.UtcNow), token);
        await workflow.EnrichAsync(result, source, password, token);
        token.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>A korábban mért SQL és JSON feldolgozása. Adatbázis-műveletet nem indít.</summary>
    public async Task<SqlRewriteComparison> ReadComparisonAsync(SqlRewriteSuggestion suggestion, RewriteExecutionReport execution,
        DatabaseConnectionOptions options, CancellationToken token = default)
    {
        var source = options.Copy();
        var originalSql = await AnalyzeSingleAsync(suggestion.OriginalSql, token);
        var suggestedSql = await AnalyzeSingleAsync(suggestion.SuggestedSql, token);
        var original = await AnalyzePlanAsync(originalSql, execution.OriginalPlanJson,
            PlanOrigin.FromDatabase(source, suggestion.OriginalSql, originalSql.Summary.Statements[0].StatementIndex, PlanCaptureMode.Actual, execution.CapturedAt), token);
        var suggested = await AnalyzePlanAsync(suggestedSql, execution.SuggestedPlanJson,
            PlanOrigin.FromDatabase(source, suggestion.SuggestedSql, suggestedSql.Summary.Statements[0].StatementIndex, PlanCaptureMode.Actual, execution.CapturedAt), token);
        return new(original, suggestion, suggested.Pair.Plan, suggested.SqlFindings, suggested.PlanFindings, suggested.Pair.Statement) { Execution = execution };
    }

    /// <summary>A ténylegesen összehasonlított tervekből állítja össze a két oldal megjeleníthető elemzését.</summary>
    public (SqlRewriteComparison Comparison, CombinedAnalysisResult Suggested) CompleteComparison(SqlRewriteComparison comparison)
    {
        var original = workflow.Combine(new(comparison.Original.Pair.Statement, comparison.ComparisonOriginalPlan), comparison.Original.SqlFindings, comparison.ComparisonOriginalFindings);
        if (comparison.Original.IndexAssessment is { } assessment) original.SetIndexAssessment(assessment);
        var suggested = workflow.Combine(new(comparison.SuggestedStatement, comparison.SuggestedPlan), comparison.SqlFindings, comparison.PlanFindings);
        return (comparison with { Original = original, MeasuredOriginalPlan = null, MeasuredOriginalFindings = null }, suggested);
    }

    /// <summary>A későbbi SQL–terv párosításhoz pontosan egy érvényes SELECT összegzését adja vissza.</summary>
    private async Task<SqlDocumentAnalysis> AnalyzeSingleAsync(string sql, CancellationToken token)
    {
        var analysis = await workflow.AnalyzeSqlAsync(sql, token);
        token.ThrowIfCancellationRequested();
        if (!analysis.Summary.IsSuccess || analysis.Summary.Statements.Count != 1 || analysis.Summary.Statements[0].StatementType != "SELECT")
            throw new InvalidOperationException("Egyetlen érvényes SELECT lekérdezést adj meg.");
        return analysis;
    }

    /// <summary>Az egyetlen JSON-tervet az SQL összegzésével és a tervszabályok találataival párosítja.</summary>
    private async Task<CombinedAnalysisResult> AnalyzePlanAsync(SqlDocumentAnalysis analysis, string json, PlanOrigin origin, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var plans = workflow.ParsePlans(json, origin);
        if (plans.Count != 1) throw new InvalidOperationException("Az SQL-hez nem pontosan egy végrehajtási terv tartozik.");
        var findings = await workflow.AnalyzePlansAsync(plans, token);
        token.ThrowIfCancellationRequested();
        return workflow.Combine(new(analysis.Summary.Statements[0], plans[0]), analysis.Findings, findings);
    }
}
