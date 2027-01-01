using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IRewriteExecutionService
{
    /// <summary>Összehasonlítja a két SELECT sorait és ismétlődéseit, majd bemelegítés után párokban méri őket.</summary>
    Task<RewriteExecutionReport> RunMeasuredAsync(DatabaseConnectionOptions options, string password, string originalSql,
        string suggestedSql, int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}
