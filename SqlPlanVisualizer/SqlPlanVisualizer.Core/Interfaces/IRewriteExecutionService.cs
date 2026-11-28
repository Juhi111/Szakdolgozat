using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRewriteExecutionService
{
    Task<RewriteExecutionReport> RunAsync(DatabaseConnectionOptions options, string password, string originalSql,
        string suggestedSql, CancellationToken cancellationToken = default);
}
