using Npgsql;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az olvasási tranzakciók közös beállításai. Az izoláció és a séma jogosultságának ellenőrzése a hívóé.</summary>
internal static class PostgreSqlReadSession
{
    private const int LockTimeoutSeconds = 3;
    internal static async Task ConfigureAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand($"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '{RewriteMeasurementLimits.MetadataTimeoutMilliseconds}ms'; SET LOCAL lock_timeout = '{LockTimeoutSeconds}s';", connection, transaction);
        await command.ExecuteNonQueryAsync(token);
    }

    internal static async Task SetSearchPathAsync(string schema, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("SELECT pg_catalog.set_config('search_path', 'pg_catalog, ' || pg_catalog.quote_ident($1) || ', pg_temp', true)", connection, transaction);
        command.Parameters.AddWithValue(schema);
        await command.ExecuteScalarAsync(token);
    }
}
