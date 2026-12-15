using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRewriteExecutionService
{
    Task<RewriteExecutionReport> RunAsync(DatabaseConnectionOptions options, string password, string originalSql,
        string suggestedSql, CancellationToken cancellationToken = default);
    Task<RewriteExecutionReport> RunMeasuredAsync(DatabaseConnectionOptions options, string password, string originalSql,
        string suggestedSql, int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        => measurementPairs == RewriteMeasurementPolicy.DefaultPairs ? RunAsync(options, password, originalSql, suggestedSql, cancellationToken)
            : throw new NotSupportedException("Ez a mérési szolgáltatás csak öt mérési párt támogat.");
}
