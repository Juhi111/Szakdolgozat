using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Analysis.PlanRules;

/// <summary>A join és index-újraellenőrzés eldobásai. A dolgozók adatait nem adjuk hozzá még egyszer.</summary>
public sealed class AdditionalRemovalRule(double minimumRemovedRows = 10000) : IPlanAnalysisRule
{
    private readonly double _minimum = double.IsFinite(minimumRemovedRows) && minimumRemovedRows > 0
        ? minimumRemovedRows : throw new ArgumentOutOfRangeException(nameof(minimumRemovedRows));
    public List<PlanAnalysisFinding> Analyze(PlanNode node, PlanAnalysisContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        var findings = new List<PlanAnalysisFinding>();
        if (node.ActualLoops is not double loops || !double.IsFinite(loops) || loops <= 0)
            return findings;
        foreach (var join in new[] { true, false })
        {
            if (join && node.NodeType is not ("Nested Loop" or "Hash Join" or "Merge Join"))
                continue;
            if (!join && node.NodeType is not ("Bitmap Heap Scan" or "Index Scan" or "Index Only Scan"))
                continue;
            string field = join ? "Rows Removed by Join Filter" : "Rows Removed by Index Recheck";
            if (!PlanNodePropertyReader.TryReadDouble(node, field, out double removed) || removed <= 0)
                continue;
            double total = removed * loops;
            if (!double.IsFinite(total) || total < _minimum)
                continue;
            findings.Add(new(node)
            {
                RuleId = join ? "HIGH_JOIN_FILTER_REMOVAL" : "HIGH_INDEX_RECHECK_REMOVAL",
                Title = join ? "Az összekapcsolás sok sorpárt elvetett" : "Az index találatai közül sok kiesett az újraellenőrzésen",
                Description = $"A(z) {node.NodeType} műveletnél a {field} értéke végrehajtásonként átlagosan {removed:N0}, az ismétlések száma {loops:N0}. Ez összesen körülbelül {total:N0} elvetett " +
                    (join ? "sorpárt jelent. Nem az összes lehetséges sorpár számát látjuk, és ebből nem állapítható meg a JOIN feltétel típusa." : "sort jelent. Az index által megjelölt jelöltek nem mind feleltek meg a pontos feltételnek; ez nem adatvesztés."),
                Recommendation = join ? "Nézd meg a Join Filter feltételt és a bemenő táblák szűrését. A korábbi szűrés vagy más elérési út segíthet, de a külső JOIN jelentését meg kell őrizni. Az eldobásszám önmagában nem bizonyít lassulást."
                    : "Vizsgáld meg a Recheck Cond feltételt, az index típusát és a lossy blokkokat. A memória emelése csak akkor lehet célzott megoldás, ha valóban memóriahiány okozza a lap szintű bitmapet.",
                Assessment = new()
                {
                    Evidence = [new(EvidenceSource.MeasuredPlan, field + " (átlag / végrehajtás)", removed, "sor"), new(EvidenceSource.MeasuredPlan, "Actual Loops", loops), new(EvidenceSource.MeasuredPlan, "Becsült összes eldobás", total, "sor")]
                }
            });
        }
        return findings;
    }
}
