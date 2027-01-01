using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

/// <summary>A rutin SELECT-jeinek közös előkészítése, mérése és visszaillesztése; a tömeges nézet ezt ismétli.</summary>
public interface IRoutineOptimizationService
{
    /// <summary>Kiemeli az önállóan vizsgálható SELECT-eket, és előállítja a visszailleszthető átírási tervet.</summary>
    Task<RoutineOptimizationPlan> PrepareAsync(RoutineSource source, DatabaseConnectionOptions options, string password,
        CancellationToken token = default);
    /// <summary>A tesztesetekkel kitöltött SELECT-eket ellenőrzi és méri; a teljes rutint nem hívja meg.</summary>
    Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
        DatabaseConnectionOptions sourceOptions, string sourcePassword,
        IProgress<string>? progress = null, CancellationToken token = default);
    /// <summary>Az ismert paraméter–oszlop kapcsolatok alapján tesztértékeket keres; a találatot majd a mérés igazolja.</summary>
    Task<RoutineTestValueSuggestions> SuggestTestCasesAsync(RoutineOptimizationPlan plan, IReadOnlyList<string> currentArguments,
        DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default, bool preserveExisting = false)
        => Task.FromResult(new RoutineTestValueSuggestions([], "Ez a szolgáltatás még nem tud tesztértékeket javasolni."));
    /// <summary>Csak az aktuális tervhez és sikeres méréshez tartozó rutinmódosítást adja át mentésre.</summary>
    Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions, string sourcePassword,
        CancellationToken token = default);
}
