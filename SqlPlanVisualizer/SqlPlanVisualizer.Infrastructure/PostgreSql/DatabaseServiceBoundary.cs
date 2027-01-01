using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public static class DatabaseServiceBoundary
{
    public static IDatabaseExplainService ForExplain(IDatabaseExplainService service) => service is ExplainBoundary ? service : new ExplainBoundary(service);
    public static IDatabaseConnectionService ForConnection(IDatabaseConnectionService service) => service is ConnectionBoundary ? service : new ConnectionBoundary(service);

    /// <summary>Az Npgsql-hibát felhasználónak adható hibává alakítja, a kért megszakítást változatlanul továbbengedi.</summary>
    private static async Task<T> Run<T>(Func<Task<T>> operation, CancellationToken token)
    {
        try
        {
            return await operation();
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            token.ThrowIfCancellationRequested();
            DiagnosticLog.Default.Write("DatabaseOperation", ex);
            throw CreateError(ex);
        }
    }

    /// <summary>SQLSTATE és belső timeout alapján választ üzenetet; a nyers adatbázishiba szövegét nem adja tovább.</summary>
    internal static DatabaseOperationException CreateError(Exception error, string operation = "Az adatbázis-művelet")
    {
        ArgumentNullException.ThrowIfNull(error);
        string? state = null;
        bool timedOut = false;
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            string? currentState = current is DatabaseOperationException known ? known.SqlState : (current as System.Data.Common.DbException)?.SqlState;
            state ??= currentState;
            timedOut |= current is TimeoutException or DatabaseOperationException { TimedOut: true } || currentState == "57014";
        }
        operation = string.IsNullOrWhiteSpace(operation) ? "Az adatbázis-művelet" : operation.Trim();
        string message = timedOut ? $"{operation} időkorlát vagy szerveroldali megszakítás miatt leállt." :
            state == "55P03" ? $"{operation}: az adatbázis egy zárolás miatt nem tudta végrehajtani a műveletet. Próbáld újra később." :
            state is { Length: 5 } && state.All(char.IsAsciiLetterOrDigit) ? $"{operation}: PostgreSQL-hiba ({state}). Ellenőrizd az SQL-t, az objektumokat és a jogosultságokat." :
            $"{operation}: adatbázis-kapcsolati hiba. Ellenőrizd a szerver elérhetőségét és a kapcsolat beállításait.";
        return new(message, state, timedOut, error);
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
