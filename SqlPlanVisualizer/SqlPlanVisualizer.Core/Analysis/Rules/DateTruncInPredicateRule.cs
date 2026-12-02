using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Analysis.Rules;
public sealed class DateTruncInPredicateRule : ISqlAnalysisRule
{
    public List<SqlAnalysisFinding> Analyze(SqlStatementSummary statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return statement.DateTruncOccurrences.Select(o => new SqlAnalysisFinding
        {
            StatementIndex = statement.StatementIndex,
            RuleId = "DATE_TRUNC_IN_PREDICATE",
            Title = "Csonkolt dátumra szűrünk",
            Description = $"A date_trunc('{o.Part}', {o.Column}) kifejezés az időbélyegnek csak egy időszakra csonkolt értékét vizsgálja.",
            Recommendation = "Egy konkrét időszak keresése közvetlen alsó és felső határral is kifejezhető. Az automatikus javaslat nap, hónap vagy év kezdetére megadott egyenlőséget és igazolt timestamp típust támogat; más típusnál vagy időzónás értéknél külön ellenőrzés kell. A meglévő kifejezésindexet is vedd figyelembe.",
            SourceOffset = o.SourceOffset,
            Assessment = new() { SourceOffset = o.SourceOffset, Evidence = [new(EvidenceSource.SqlSyntax, "date_trunc egy szűrésben")] }
        }).ToList();
    }
}
