using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces
{
    public interface IDatabaseExplainService
    {
        /// <summary>Becsült EXPLAIN JSON-t kér; az ANALYZE nélküli tervezés nem méri le a SELECT-et.</summary>
        Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default);
        /// <summary>EXPLAIN ANALYZE JSON-t kér, ezért a SELECT ténylegesen lefut.</summary>
        Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default);
    }
}
