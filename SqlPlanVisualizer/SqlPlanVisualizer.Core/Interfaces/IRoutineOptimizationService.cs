using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

/// <summary>A rutin SELECT-jeinek közös előkészítése, mérése és visszaillesztése; a tömeges nézet ezt ismétli.</summary>
public interface IRoutineOptimizationService
{
    RoutineOptimizationPlan Prepare(RoutineSource source);
    Task<RoutineOptimizationPlan> PrepareAsync(RoutineSource source, DatabaseConnectionOptions options, string password,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(Prepare(source));
    }
    Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
        DatabaseConnectionOptions sourceOptions, string sourcePassword,
        IProgress<string>? progress = null, CancellationToken token = default);
    Task<RoutineTestValueSuggestions> SuggestTestCasesAsync(RoutineOptimizationPlan plan, IReadOnlyList<string> currentArguments,
        DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default, bool preserveExisting = false)
        => Task.FromResult(new RoutineTestValueSuggestions([], "Ez a szolgáltatás még nem tud tesztértékeket javasolni."));
    Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions, string sourcePassword,
        CancellationToken token = default);
}
