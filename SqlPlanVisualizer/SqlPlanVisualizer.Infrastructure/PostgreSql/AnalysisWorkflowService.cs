using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Felülettől független elemzési műveletek. Nem kezel WPF-állapotot vagy kiválasztást.</summary>
public sealed class AnalysisWorkflowService(SqlAnalysisService sqlAnalysis, PlanAnalysisService planAnalysis,
    CombinedAnalysisService combinedAnalysis, IDatabaseIndexMetadataService metadata) : IAnalysisWorkflowService
{
    private readonly PostgreSqlQueryService _query = new();
    private readonly PostgreSqlPlanService _plans = new();

    public SqlParseSummary ParseSql(string sql) => _query.ParseSummary(sql);

    public Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        var summary = _query.ParseSummary(sql);
        var findings = summary.IsSuccess ? sqlAnalysis.Analyze(summary.Statements) : new List<SqlAnalysisFinding>();
        token.ThrowIfCancellationRequested();
        return new SqlDocumentAnalysis(summary, findings);
    }, token);

    public Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default) => Task.Run<IReadOnlyList<PlanAnalysisFinding>>(() =>
    {
        token.ThrowIfCancellationRequested();
        var findings = planAnalysis.AnalyzePlans(plans);
        token.ThrowIfCancellationRequested();
        return findings;
    }, token);

    public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null) => _plans.ParsePlans(json, origin);
    public CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings) => combinedAnalysis.Analyze(pair, sqlFindings, planFindings);

    public async Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var report = await new IndexMetadataAnalysisService(metadata).LoadAsync(result, options.Copy(), password, token);
            token.ThrowIfCancellationRequested();
            result.SetDatabaseMetadata(report);
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            token.ThrowIfCancellationRequested();
            DiagnosticLog.Default.Write("MetadataEnrichment", ex);
            result.SetDatabaseMetadata(new(DateTimeOffset.Now, "Sikertelen metaadat-lekérés", [],
                ["Az adatbázis kiegészítő adatait nem sikerült lekérni. Az SQL és a terv elemzése elkészült; az adatbázisfüggő feltételek ellenőrizetlenek maradtak."]));
        }
    }

    public IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result)
    {
        if (result.DatabaseMetadata is null)
            return new PostgreSqlMetadataService();
        var origin = result.Pair.Plan.Origin!;
        var source = new DatabaseConnectionOptions { Host = origin.Host!, Port = origin.Port!.Value, Database = origin.Database!, Schema = origin.Schema!, Username = origin.Username! };
        var data = result.DatabaseMetadata.Tables.ToDictionary(t => new DatabaseTableReference(t.Metadata.Schema, t.Metadata.Table), t => (DatabaseTableMetadata?)t.Metadata);
        foreach (var group in result.DatabaseMetadata.Tables.GroupBy(t => t.Metadata.Table))
        {
            var resolved = group.FirstOrDefault(t => t.Metadata.Schema == "pg_catalog") ?? group.FirstOrDefault(t => t.Metadata.Schema == source.Schema);
            if (resolved is not null)
                data[new(null, group.Key)] = resolved.Metadata;
        }
        return new AnalysisMetadataSnapshotReader(source, data, capturedAt: result.DatabaseMetadata.CapturedAt);
    }
}
