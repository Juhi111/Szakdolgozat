using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public sealed record SqlDocumentAnalysis(SqlParseSummary Summary, IReadOnlyList<SqlAnalysisFinding> Findings);

public interface IAnalysisWorkflowService
{
    SqlParseSummary ParseSql(string sql);
    Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default);
    Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default);
    List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null);
    CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings);
    Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default);
    IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result);
}
