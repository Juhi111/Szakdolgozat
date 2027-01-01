using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public sealed record SqlDocumentAnalysis(SqlParseSummary Summary, IReadOnlyList<SqlAnalysisFinding> Findings);

public interface IAnalysisWorkflowService
{
    /// <summary>Az SQL szintaxisát és a felismerhető mintákat dolgozza fel, adatbázis-futtatás nélkül.</summary>
    SqlParseSummary ParseSql(string sql);
    /// <summary>A feldolgozott SQL-hez statikus megállapításokat készít; a megszakítás nem publikálhat félkész eredményt.</summary>
    Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default);
    /// <summary>A már rendelkezésre álló terveket vizsgálja; önmagában nem kér új EXPLAIN-t.</summary>
    Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default);
    /// <summary>Az EXPLAIN JSON-t tervmodellekké alakítja, a megadott eredetadatot a tervekhez rendelve.</summary>
    List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null);
    /// <summary>Egy kijelölt SQL–terv pár egyező előfordulásaiból kapcsolt megállapításokat készít.</summary>
    CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings);
    /// <summary>Az élő adatbázis metaadataival pontosítja a megállapításokat; nem módosít táblát vagy indexet.</summary>
    Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default);
}
