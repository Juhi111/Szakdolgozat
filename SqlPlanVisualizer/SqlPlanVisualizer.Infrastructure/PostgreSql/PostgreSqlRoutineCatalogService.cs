using Npgsql;
using NpgsqlTypes;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Csak a katalógust olvassa; a keresett rutinokat nem hajtja végre.</summary>
public sealed class PostgreSqlRoutineCatalogService : IRoutineScanCatalogService
{
    public const int ResultLimit = 200;
    public async Task<IReadOnlyList<RoutineSource>> ListAllAsync(DatabaseConnectionOptions options, string password, string schema, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        await using var connection = new NpgsqlConnection(PostgreSqlConnectionStringFactory.Create(options.Copy(), password));
        await connection.OpenAsync(token);
        const string sql = """
            SELECT p.oid, n.nspname, p.proname, p.prokind::text,
                   pg_catalog.pg_get_function_identity_arguments(p.oid), pg_catalog.pg_get_functiondef(p.oid)
            FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
            WHERE p.prokind IN ('f', 'p') AND n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
              AND (@schema = '' OR n.nspname = @schema)
            ORDER BY n.nspname, p.proname, p.oid
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("schema", NpgsqlDbType.Text, schema);
        await using var reader = await command.ExecuteReaderAsync(token);
        var results = new List<RoutineSource>();
        while (await reader.ReadAsync(token))
            results.Add(new(new(reader.GetFieldValue<uint>(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4)), reader.GetString(5)));
        return results;
    }

    public async Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        await using var connection = new NpgsqlConnection(PostgreSqlConnectionStringFactory.Create(options.Copy(), password));
        await connection.OpenAsync(token);
        const string sql = """
            SELECT p.oid, n.nspname, p.proname, p.prokind::text, pg_catalog.pg_get_function_identity_arguments(p.oid)
            FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
            WHERE p.prokind IN ('f', 'p') AND n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
              AND (@schema = '' OR n.nspname = @schema)
              AND pg_catalog.strpos(pg_catalog.lower(p.proname), pg_catalog.lower(@name)) > 0
            ORDER BY n.nspname, p.proname, pg_catalog.pg_get_function_identity_arguments(p.oid), p.oid
            LIMIT @limit
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("schema", NpgsqlDbType.Text, schema);
        command.Parameters.AddWithValue("name", NpgsqlDbType.Text, name);
        command.Parameters.AddWithValue("limit", ResultLimit + 1);
        await using var reader = await command.ExecuteReaderAsync(token);
        var results = new List<DatabaseRoutine>();
        while (await reader.ReadAsync(token))
            results.Add(new(reader.GetFieldValue<uint>(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4)));
        return results;
    }

    public async Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        await using var connection = new NpgsqlConnection(PostgreSqlConnectionStringFactory.Create(options.Copy(), password));
        await connection.OpenAsync(token);
        return await ReadDefinitionAsync(connection, null, routine, token);
    }

    /// <summary>A katalógus és a tranzakciós mentés ugyanazzal a teljes rutinazonossággal olvassa a definíciót.</summary>
    internal static async Task<string?> ReadDefinitionAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        DatabaseRoutine routine, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        const string sql = """
            SELECT pg_catalog.pg_get_functiondef(p.oid)
            FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
            WHERE p.oid = @oid AND p.prokind::text = @kind AND p.prokind IN ('f', 'p')
              AND n.nspname = @schema AND p.proname = @name
              AND pg_catalog.pg_get_function_identity_arguments(p.oid) = @arguments
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("oid", NpgsqlDbType.Oid, routine.Oid);
        command.Parameters.AddWithValue("kind", routine.Kind);
        command.Parameters.AddWithValue("schema", routine.Schema);
        command.Parameters.AddWithValue("name", routine.Name);
        command.Parameters.AddWithValue("arguments", routine.Arguments);
        return await command.ExecuteScalarAsync(token) as string;
    }
}
