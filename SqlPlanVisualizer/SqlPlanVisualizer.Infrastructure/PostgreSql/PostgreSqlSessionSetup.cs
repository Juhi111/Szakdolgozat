using Npgsql;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Közös tranzakcióbeállítások; az izolációt és a sémaellenőrzés szükségességét a hívó határozza meg.</summary>
internal static class PostgreSqlSessionSetup
{
    private const int LockTimeoutSeconds = 3;
    /// <summary>A tranzakciót csak olvashatóvá teszi, és szerveroldali lekérdezési, illetve zárolási időkorlátot állít be.</summary>
    internal static async Task ConfigureReadOnlyAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand($"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '{RewriteMeasurementLimits.MetadataTimeoutMilliseconds}ms'; SET LOCAL lock_timeout = '{LockTimeoutSeconds}s';", connection, transaction);
        await command.ExecuteNonQueryAsync(token);
    }

    /// <summary>Biztonságosan idézett sémával állítja be a névfeloldást: pg_catalog, kijelölt séma, végül pg_temp.</summary>
    internal static async Task SetSearchPathAsync(string schema, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token, bool requireUsage = false)
    {
        const string setPath = "SELECT pg_catalog.set_config('search_path', 'pg_catalog, ' || pg_catalog.quote_ident($1) || ', pg_temp', true)";
        string sql = requireUsage ? setPath + " FROM pg_catalog.pg_namespace WHERE nspname = $1 AND pg_catalog.has_schema_privilege(oid, 'USAGE')" : setPath;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(schema);
        if (await command.ExecuteScalarAsync(token) is not string && requireUsage)
            throw new InvalidOperationException("A megadott séma nem létezik, vagy nincs hozzá használati jogosultság.");
    }
}
