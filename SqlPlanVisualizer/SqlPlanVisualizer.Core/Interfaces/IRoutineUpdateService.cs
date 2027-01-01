using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRoutineUpdateService
{
    /// <summary>Újraellenőrzi a rutin azonosságát és definícióját, majd tranzakcióban menti a cserét.</summary>
    Task ApplyAsync(DatabaseConnectionOptions options, string password, RoutineUpdateRequest request, CancellationToken token = default);
}
