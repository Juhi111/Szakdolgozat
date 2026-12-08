using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

/// <summary>Az összes felhasználói rutin definíciója, a kereső találati korlátja nélkül.</summary>
public interface IRoutineScanCatalogService : IRoutineCatalogService
{
    Task<IReadOnlyList<RoutineSource>> ListAllAsync(DatabaseConnectionOptions options, string password, string schema, CancellationToken token = default);
}

public sealed record RoutineSource(DatabaseRoutine Routine, string Definition);
