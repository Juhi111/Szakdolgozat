using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IQuickOptimizationMeasurementService
{
    /// <summary>Egy javaslatból teljes, megjeleníthető összehasonlítást készít az előfeltételek és az eredmény ellenőrzésével.</summary>
    Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password,
        int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default);
}
