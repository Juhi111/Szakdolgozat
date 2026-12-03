using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRoutineUpdateService
{
    Task ApplyAsync(DatabaseConnectionOptions options, string password, RoutineUpdateRequest request, CancellationToken token = default);
}
