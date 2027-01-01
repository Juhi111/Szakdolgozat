using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Analysis.Rules;

/// <summary>Szándékellenőrzést igénylő megfigyelések; soha nem automatikus átírások.</summary>
public sealed class SemanticSafetyRule : ISqlAnalysisRule
{
    /// <summary>A collector szemantikai figyelmeztetéseit a felület által használt találatokká alakítja.</summary>
    public List<SqlAnalysisFinding> Analyze(SqlStatementSummary statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return statement.SemanticObservations.Select(o => new SqlAnalysisFinding
        {
            StatementIndex = statement.StatementIndex,
            RuleId = o.RuleId,
            Title = o.Title,
            Description = o.Description,
            Recommendation = o.Recommendation,
            SourceOffset = o.SourceOffset,
            Assessment = new()
            {
                SourceOffset = o.SourceOffset,
                Evidence = [new(EvidenceSource.SqlSyntax, o.Description)]
            }
        }).ToList();
    }
}
