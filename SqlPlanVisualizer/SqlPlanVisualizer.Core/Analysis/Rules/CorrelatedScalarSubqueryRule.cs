using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Analysis.Rules;
public sealed class CorrelatedScalarSubqueryRule : ISqlAnalysisRule
{
    /// <summary>A külső sorra hivatkozó kimeneti alkérdésekre hívja fel a figyelmet, a kimeneti pozíció megőrzésével.</summary>
    public List<SqlAnalysisFinding> Analyze(SqlStatementSummary statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return statement.CorrelatedScalarOccurrences.Select(o => new SqlAnalysisFinding
        {
            StatementIndex = statement.StatementIndex,
            RuleId = "CORRELATED_SCALAR_SUBQUERY",
            Title = "A kimeneti alkérdés a külső sorra hivatkozik",
            Description = $"A SELECT lista {o.TargetIndex + 1}. kifejezése skalár alkérdés, amely minősített oszlophivatkozással a külső lekérdezéstől függ. A tényleges ismétlések számát az SQL szövege nem mutatja meg.",
            Recommendation = "Nézd meg a kapcsolódó SubPlan ismétlésszámát és futási idejét. Ha sok munkát ismétel, vizsgáld meg az előzetes összesítést vagy JOIN-t. Automatikus cserét nem végzünk: a sorok száma, a NULL-kezelés és a több találatra adott hiba megőrzendő.",
            SourceOffset = o.SourceOffset,
            Assessment = new() { SourceOffset = o.SourceOffset, Evidence = [new(EvidenceSource.SqlSyntax, "Minősített külső oszlophivatkozás a skalár kimenetben")] }
        }).ToList();
    }
}
