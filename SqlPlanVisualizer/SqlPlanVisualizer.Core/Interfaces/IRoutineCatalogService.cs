using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRoutineCatalogService
{
    /// <summary>Katalógusadatból keres rutinokat; a keresés még nem elemzi a teljes definíciókat.</summary>
    Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default);
    /// <summary>A kijelölt rutin teljes CREATE definícióját olvassa vissza a szerverről.</summary>
    Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default);
}

public sealed record RoutineSource(DatabaseRoutine Routine, string Definition);
