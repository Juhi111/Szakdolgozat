using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IDatabaseIndexMetadataService
{
    /// <summary>Feloldja a táblahivatkozást, és lekéri az oszlopok, kulcsok és indexek katalógusadatait.</summary>
    Task<DatabaseTableMetadata?> GetTableAsync(DatabaseConnectionOptions options, string password,
        DatabaseTableReference table, CancellationToken cancellationToken = default);
}
