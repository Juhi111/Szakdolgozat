using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class MainViewModel
{
    public CombinedAnalysisResult? VisualizationResult
    {
        get
        {
            var plan = SelectedSummaryPlan ?? _loadedPlans.FirstOrDefault();
            if (plan is null || !PlanRoots.Contains(plan.Root))
                return null;
            if (_analyzedSqlText == SqlText && _summaryPair is { } pair && ReferenceEquals(pair.Plan, plan) &&
                ReferenceEquals(pair.Statement, SelectedSummaryStatement) && _preparedResults.TryGetValue(plan, out var result))
                return result;
            // Kifejezett párosítás előtt csak a saját terv találatait mutatjuk; SQL-kapcsolatot nem feltételezünk.
            return new CombinedAnalysisResult(new(new()
            {
                StatementIndex = 1
            }, plan), [],
                PlanSuggestions.Where(f => f.PlanIndex == plan.PlanIndex));
        }
    }
}
