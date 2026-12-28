using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az SQL-javaslathoz valódi forrástervet készít, majd a meglévő összehasonlítót használja.</summary>
public sealed class QuickOptimizationMeasurementService(IAnalysisWorkflowService workflow, IDatabaseExplainService explainService,
    SqlRewriteComparisonService comparisonService) : IQuickOptimizationMeasurementService
{
    private readonly IDatabaseExplainService _explain = DatabaseServiceBoundary.ForExplain(explainService);

    public async Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password,
        int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(password);
        if (measurementPairs != RewriteMeasurementPolicy.DefaultPairs)
            throw new ArgumentOutOfRangeException(nameof(measurementPairs));
        var snapshot = options.Copy();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(RewriteMeasurementLimits.Default.QuickWorkflowTimeout(measurementPairs));
        var token = deadline.Token;
        token.ThrowIfCancellationRequested();
        var analysis = await workflow.AnalyzeSqlAsync(suggestion.OriginalSql, token);
        token.ThrowIfCancellationRequested();
        if (!analysis.Summary.IsSuccess || analysis.Summary.Statements.Count != 1 || analysis.Summary.Statements[0].StatementType != "SELECT")
            throw new InvalidOperationException("A méréshez egyetlen érvényes SELECT utasítás szükséges.");

        progress?.Report("Az eredeti SQL becsült tervének lekérése…");
        string json = await _explain.GetEstimatedPlanAsync(snapshot, password, suggestion.OriginalSql, token);
        token.ThrowIfCancellationRequested();
        var statement = analysis.Summary.Statements[0];
        var origin = new PlanOrigin
        {
            Source = PlanSourceKind.Database,
            Mode = PlanCaptureMode.Estimated,
            CapturedAt = DateTimeOffset.UtcNow,
            SqlText = suggestion.OriginalSql,
            DocumentHash = PlanOriginMatcher.HashDocument(suggestion.OriginalSql),
            StatementIndex = statement.StatementIndex,
            Host = snapshot.Host,
            Port = snapshot.Port,
            Database = snapshot.Database,
            Schema = snapshot.Schema,
            Username = snapshot.Username
        };
        var plans = workflow.ParsePlans(json, origin);
        if (plans.Count != 1)
            throw new InvalidOperationException("Az eredeti SQL nem pontosan egy végrehajtási tervet adott vissza.");
        var findings = await workflow.AnalyzePlansAsync(plans, token);
        token.ThrowIfCancellationRequested();
        var original = workflow.Combine(new StatementPlanPair(statement, plans[0]), analysis.Findings, findings);

        progress?.Report("Az átírás alkalmazási feltételeinek ellenőrzése…");
        var result = await comparisonService.CompareAsync(original, suggestion, snapshot, password, true, token, measurementPairs, progress);
        token.ThrowIfCancellationRequested();
        if (result.Execution is null)
            throw new InvalidOperationException("Nem érkezett teljes eredményellenőrzés és ismételt mérés.");
        progress?.Report("A mért eredeti terv adatbázisadatainak pontosítása…");
        var measuredOriginal = workflow.Combine(new StatementPlanPair(statement, result.ComparisonOriginalPlan),
            result.Original.SqlFindings, result.ComparisonOriginalFindings);
        await workflow.EnrichAsync(measuredOriginal, snapshot, password, token);
        token.ThrowIfCancellationRequested();
        return result with { Original = measuredOriginal, MeasuredOriginalPlan = null, MeasuredOriginalFindings = null };
    }
}
