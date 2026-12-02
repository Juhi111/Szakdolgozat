using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public static class DatabaseServiceBoundary
{
    public static IDatabaseExplainService ForExplain(IDatabaseExplainService service) => service is ExplainBoundary ? service : new ExplainBoundary(service);
    public static IDatabaseConnectionService ForConnection(IDatabaseConnectionService service) => service is ConnectionBoundary ? service : new ConnectionBoundary(service);

    private static async Task<T> Run<T>(Func<Task<T>> operation, CancellationToken token)
    {
        try
        {
            return await operation();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            token.ThrowIfCancellationRequested();
            DiagnosticLog.Default.Write("DatabaseOperation", ex);
            string? state = (ex as PostgresException)?.SqlState;
            bool timedOut = ex is TimeoutException || ex.InnerException is TimeoutException || state == "57014";
            string message = timedOut ? "Az adatbázis-művelet időkorlát vagy szerveroldali megszakítás miatt leállt." :
                state is not null ? $"PostgreSQL-hiba ({state}). Ellenőrizd az SQL-t, az objektumokat és a jogosultságokat." :
                "Adatbázis-kapcsolati hiba. Ellenőrizd a szerver elérhetőségét és a kapcsolat beállításait.";
            throw new DatabaseOperationException(message, state, timedOut, ex);
        }
    }

    private sealed class ExplainBoundary(IDatabaseExplainService service) : IDatabaseExplainService
    {
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) =>
            Run(() => service.GetEstimatedPlanAsync(options, password, sql, cancellationToken), cancellationToken);
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) =>
            Run(() => service.GetActualPlanAsync(options, password, sql, cancellationToken), cancellationToken);
    }

    private sealed class ConnectionBoundary(IDatabaseConnectionService service) : IDatabaseConnectionService
    {
        public Task<DatabaseConnectionInfo> TestConnectionAsync(DatabaseConnectionOptions options, string password, CancellationToken cancellationToken = default) =>
            Run(() => service.TestConnectionAsync(options, password, cancellationToken), cancellationToken);
    }
}
