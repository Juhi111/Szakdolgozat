using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRoutineTestService
{
    Task<RoutineTestReport> TestAsync(DatabaseConnectionOptions options, string password, RoutineTestRequest request,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}
