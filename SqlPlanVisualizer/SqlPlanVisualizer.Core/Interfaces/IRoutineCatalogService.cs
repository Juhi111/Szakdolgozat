using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRoutineCatalogService
{
    Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default);
    Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default);
}

public sealed record RoutineSource(DatabaseRoutine Routine, string Definition);
