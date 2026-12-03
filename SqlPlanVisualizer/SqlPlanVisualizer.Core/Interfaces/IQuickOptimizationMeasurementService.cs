using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IQuickOptimizationMeasurementService
{
    Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password,
        int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}
