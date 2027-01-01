using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Analysis.Rules;
public sealed class DateTruncInPredicateRule : ISqlAnalysisRule
{
    /// <summary>A date_trunc alapú szűréseket jelzi; a dátumhatárok előállítása az átírási réteg feladata.</summary>
    public List<SqlAnalysisFinding> Analyze(SqlStatementSummary statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return statement.DateTruncOccurrences.Select(o => new SqlAnalysisFinding
        {
            StatementIndex = statement.StatementIndex,
            RuleId = "DATE_TRUNC_IN_PREDICATE",
            Title = "Csonkolt dátumra szűrünk",
            Description = $"A date_trunc('{o.Part}', {o.Column}) kifejezés az időbélyegnek csak egy időszakra csonkolt értékét vizsgálja.",
            Recommendation = "A keresett időszak közvetlen határokkal is megadható. Másodperctől évig több időegységet támogatunk, a hetet és a negyedévet is. A megadott határ az időszak kezdete legyen; az oszlop típusát futtatás előtt ellenőrizzük. Egy meglévő kifejezésindex az eredeti alakhoz is jó lehet.",
            SourceOffset = o.SourceOffset,
            Assessment = new() { SourceOffset = o.SourceOffset, Evidence = [new(EvidenceSource.SqlSyntax, "date_trunc egy szűrésben")] }
        }).ToList();
    }
}
