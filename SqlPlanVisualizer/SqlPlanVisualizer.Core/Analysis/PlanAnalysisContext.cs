using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Analysis
{
    /// <summary>
    /// Egy tervcsomópont helyét és szülői környezetét tárolja az elemzés során.
    /// </summary>
    public class PlanAnalysisContext
    {
        /// <summary>Az egytől számozott tervhez és a szülőhöz kapcsolja az éppen vizsgált csomópontot.</summary>
        public PlanAnalysisContext(PlanNode node, int planIndex, PlanAnalysisContext? parent = null)
        {
            ArgumentNullException.ThrowIfNull(node);

            if (planIndex < 1)
                throw new ArgumentOutOfRangeException(nameof(planIndex));

            Node = node;
            PlanIndex = planIndex;
            Parent = parent;
        }

        public string NodePath { get; init; } = "1";
        public PlanNode Node { get; }
        public int PlanIndex { get; }
        public PlanAnalysisContext? Parent { get; }
    }
}
