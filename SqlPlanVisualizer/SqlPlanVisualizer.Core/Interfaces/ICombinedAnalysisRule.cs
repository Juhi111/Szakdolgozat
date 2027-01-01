using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Interfaces
{
    public interface ICombinedAnalysisRule
    {
        /// <summary>Az SQL-ben látott mintát a hozzá rendelt terv megfigyeléseivel kapcsolja össze.</summary>
        IEnumerable<CombinedAnalysisFinding> Analyze(CombinedAnalysisResult analysis);
    }
}
