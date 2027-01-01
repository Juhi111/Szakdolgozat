using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Interfaces
{
    public interface IPlanAnalysisRule
    {
        /// <summary>Egy tervcsomópontot vizsgál; a környezet a szülőt és a stabil csomópontútvonalat adja.</summary>
        List<PlanAnalysisFinding> Analyze(PlanNode node, PlanAnalysisContext? context = null);
    }
}
