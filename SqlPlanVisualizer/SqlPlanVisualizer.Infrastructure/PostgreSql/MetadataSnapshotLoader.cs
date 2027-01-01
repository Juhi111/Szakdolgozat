using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Egy művelet táblahivatkozásait közös pillanatképbe tölti. A hiányzó adatok következményéről a hívó dönt.</summary>
internal static class MetadataSnapshotLoader
{
    /// <summary>A natív szolgáltatónál közös tranzakciós pillanatképet használ; más megvalósításnál összegyűjti az egyedi lekérések eredményét.</summary>
    public static async Task<AnalysisMetadataSnapshotReader> LoadAsync(IDatabaseIndexMetadataService service,
        DatabaseConnectionOptions options, string password, IEnumerable<DatabaseTableReference> tables, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var source = options.Copy();
        var references = tables.Distinct().Take(PostgreSqlIndexMetadataService.MaximumTables).ToArray();
        if (references.Length == 0) return new(source, new Dictionary<DatabaseTableReference, DatabaseTableMetadata?>());
        if (service is PostgreSqlIndexMetadataService postgres)
            return await postgres.LoadSnapshotAsync(source, password, references, token);

        var loaded = new Dictionary<DatabaseTableReference, DatabaseTableMetadata?>();
        var errors = new List<string>();
        foreach (var reference in references)
        {
            token.ThrowIfCancellationRequested();
            try { loaded[reference] = await service.GetTableAsync(source, password, reference, token); }
            catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException)
            {
                token.ThrowIfCancellationRequested();
                DiagnosticLog.Default.Write("MetadataSnapshot.LoadTable", ex);
                loaded[reference] = null;
                errors.Add($"{reference.Schema}.{reference.Table}: a lekérés sikertelen; ellenőrizd a kapcsolatot és a jogosultságokat.");
            }
        }
        token.ThrowIfCancellationRequested();
        return new(source, loaded, errors);
    }
}
