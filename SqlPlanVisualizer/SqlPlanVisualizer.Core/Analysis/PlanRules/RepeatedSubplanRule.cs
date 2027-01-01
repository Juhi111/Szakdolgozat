using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Analysis.PlanRules;

public sealed class RepeatedSubplanRule(double minimumLoops = 100, double minimumCumulativeMs = 10) : IPlanAnalysisRule
{
    private readonly double _loops = double.IsFinite(minimumLoops) && minimumLoops > 1 ? minimumLoops : throw new ArgumentOutOfRangeException(nameof(minimumLoops));
    private readonly double _time = double.IsFinite(minimumCumulativeMs) && minimumCumulativeMs > 0 ? minimumCumulativeMs : throw new ArgumentOutOfRangeException(nameof(minimumCumulativeMs));
    /// <summary>A SubPlan ismétlésszáma és gyermekeket is tartalmazó összesített munkaideje alapján jelez.</summary>
    public List<PlanAnalysisFinding> Analyze(PlanNode node, PlanAnalysisContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!PlanNodePropertyReader.TryReadString(node, "Parent Relationship", out var relationship) || relationship != "SubPlan" ||
            node.ActualLoops is not double loops || !double.IsFinite(loops) || loops < _loops ||
            node.ActualTotalTime is not double time || !double.IsFinite(time) || time < 0 || !double.IsFinite(time * loops) || time * loops < _time)
            return [];
        return [new(node)
        {
            RuleId = "REPEATED_SUBPLAN",
            Title = "Az alkérdés sokszor végrehajtódott",
            Description = $"Az alkérdés {loops:N0} alkalommal futott, alkalmanként átlagosan {time:N3} ms alatt. A szorzat {time * loops:N3} ms; ez a gyermekműveleteket is tartalmazó összesített munkaidő, nem külön hozzáadható futásidő.",
            Recommendation = "Ellenőrizd, mitől függ az alkérdés az aktuális külső sortól. Egy előzetes összesítés vagy JOIN csökkentheti az ismételt munkát, de meg kell őriznie a NULL-kezelést, az eredménysorok számát és a skalár alkérdés több sorra adott hibáját.",
            Assessment = new()
            {
                InclusiveTimePerLoopMs = time,
                Evidence = [new(EvidenceSource.MeasuredPlan, "Actual Loops", loops), new(EvidenceSource.MeasuredPlan, "Actual Total Time × loops (inkluzív munkaidő)", time * loops, "ms")]
            }
        }];
    }
}
