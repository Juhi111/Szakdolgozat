using PgSqlParser;
using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Csak a kért oszlop metaadatait olvassa, az EXPLAIN szolgáltatáséval azonos search_path mellett.</summary>
public sealed class PostgreSqlMetadataService : IDatabaseMetadataService
{
    /// <summary>Az EXPLAIN-éval azonos névfeloldásban olvassa a hozzáférhető oszlop típusát; bizonytalan NULL-garanciát ismeretlenként ad vissza.</summary>
    public async Task<DatabaseColumnMetadata?> GetColumnAsync(DatabaseConnectionOptions options, string password,
        DatabaseColumnReference column, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(column);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(column.Table);
        ArgumentException.ThrowIfNullOrWhiteSpace(column.Column);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = options.Copy();
        await using var connection = await PostgreSqlConnectionStringFactory.OpenAsync(PostgreSqlConnectionStringFactory.Create(snapshot, password), cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await PostgreSqlSessionSetup.ConfigureReadOnlyAsync(connection, transaction, cancellationToken);
        await PostgreSqlSessionSetup.SetSearchPathAsync(snapshot.Schema, connection, transaction, cancellationToken);
        const string sql = """
            SELECT n.nspname::text, c.relname::text, a.attname::text, tn.nspname::text, t.typname::text,
                   pg_catalog.format_type(a.atttypid, a.atttypmod), t.typtype = 'd',
                   CASE WHEN t.typtype = 'd' THEN NULL::boolean
                        WHEN a.attnotnull AND EXISTS (SELECT 1 FROM pg_catalog.pg_constraint nn WHERE nn.conrelid = c.oid
                            AND nn.contype = 'n' AND a.attnum = ANY(nn.conkey) AND NOT nn.convalidated) THEN NULL::boolean
                        ELSE NOT a.attnotnull END
            FROM pg_catalog.pg_class c
            JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_catalog.pg_attribute a ON a.attrelid = c.oid
            JOIN pg_catalog.pg_type t ON t.oid = a.atttypid
            JOIN pg_catalog.pg_namespace tn ON tn.oid = t.typnamespace
            WHERE c.oid = pg_catalog.to_regclass($1) AND a.attname = $2 AND a.attnum > 0 AND NOT a.attisdropped
              AND c.relkind IN ('r', 'p', 'v', 'm', 'f')
              AND pg_catalog.has_schema_privilege(n.oid, 'USAGE')
              AND pg_catalog.has_column_privilege(c.oid, a.attnum, 'SELECT')
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(RelationName(column));
        command.Parameters.AddWithValue(column.Column);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;
        return new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
            reader.GetString(5), reader.GetBoolean(6), reader.IsDBNull(7) ? null : reader.GetBoolean(7));
    }

    /// <summary>Azonosítóként idézi a séma- és táblanevet, mielőtt to_regclass paraméterként feloldaná.</summary>
    public static string RelationName(DatabaseColumnReference column)
    {

        return column.Schema is null ? PgIdentifier.Quote(column.Table) : PgIdentifier.Quote(column.Schema) + "." + PgIdentifier.Quote(column.Table);
    }
}
