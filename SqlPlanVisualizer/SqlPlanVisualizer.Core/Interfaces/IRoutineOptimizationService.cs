using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

/// <summary>Egy teljes rutin közös előkészítési, tesztelési és mentési folyamata; a tömeges nézet ezt ismétli.</summary>
public interface IRoutineOptimizationService
{
    RoutineOptimizationPlan Prepare(RoutineSource source);
    Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
        DatabaseConnectionOptions sourceOptions, string sourcePassword, DatabaseConnectionOptions testOptions, string testPassword,
        IProgress<string>? progress = null, CancellationToken token = default);
    Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions, string sourcePassword,
        CancellationToken token = default);
}
