using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRewriteExecutionService
{
    Task<RewriteExecutionReport> RunMeasuredAsync(DatabaseConnectionOptions options, string password, string originalSql,
        string suggestedSql, int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}
