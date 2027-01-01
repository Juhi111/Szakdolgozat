using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IDatabaseMetadataService
{
    /// <summary>Egy oszlop valódi adatbázistípusát kéri le az átírás előfeltételeinek vizsgálatához.</summary>
    Task<DatabaseColumnMetadata?> GetColumnAsync(DatabaseConnectionOptions options, string password,
        DatabaseColumnReference column, CancellationToken cancellationToken = default);
}
