using System.Data;
using Npgsql;
using NpgsqlTypes;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Egy előnézetben megmutatott rutin cseréje, egyetlen rövid tranzakcióban.</summary>
public sealed class PostgreSqlRoutineUpdateService : IRoutineUpdateService
{
    public async Task ApplyAsync(DatabaseConnectionOptions options, string password, RoutineUpdateRequest request, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        RoutineRewritePlan.Validate(request);
        var snapshot = options.Copy();
        await using var connection = new NpgsqlConnection(PostgreSqlConnectionStringFactory.Create(snapshot, password));
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            await Execute("SET LOCAL statement_timeout = '10s'; SET LOCAL lock_timeout = '5s'; SET LOCAL check_function_bodies = on", token);
            // Az alkalmazás párhuzamos mentéseit sorosítja. Külső DDL nem köteles ezt az advisory lockot használni.
            await using (var guard = new NpgsqlCommand("SELECT pg_catalog.pg_advisory_xact_lock(1936747569, @oid)", connection, transaction))
            {
                guard.Parameters.AddWithValue("oid", unchecked((int)request.Routine.Oid));
                await guard.ExecuteNonQueryAsync(token);
            }
            string? current = await ReadDefinition(token);
            if (current != request.OriginalDefinition)
                throw new InvalidOperationException("A rutin az elemzés óta megváltozott vagy megszűnt. Töltsd be újra, majd ismételd meg az elemzést és az ellenőrzést.");
            await using (var path = new NpgsqlCommand("SELECT pg_catalog.set_config('search_path', 'pg_catalog, ' || pg_catalog.quote_ident(@schema) || ', pg_temp', true)", connection, transaction))
            {
                path.Parameters.AddWithValue("schema", snapshot.Schema);
                await path.ExecuteNonQueryAsync(token);
            }
            await Execute(request.ReplacementDefinition, token);
            string? updated = await ReadDefinition(token);
            if (updated is null || RoutineSqlPreparation.Parse(updated).BodySql != RoutineSqlPreparation.Parse(request.ReplacementDefinition).BodySql)
                throw new InvalidOperationException("A módosítás visszaellenőrzése nem sikerült; a tranzakció nem kerül véglegesítésre.");
            token.ThrowIfCancellationRequested();
            try
            {
                // A véglegesítés megkezdése után a felhasználói megszakítás nem jelent biztos visszagörgetést.
                await transaction.CommitAsync(CancellationToken.None);
            }
            catch (Exception ex) when (ex is not PostgresException)
            {
                throw new RoutineCommitUncertainException("A véglegesítés visszaigazolása nem érkezett meg. Töltsd be újra a rutint, és ellenőrizd a definícióját; ne ismételd meg vakon a módosítást.", ex);
            }
        }
        catch
        {
            using var rollback = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await transaction.RollbackAsync(rollback.Token); } catch { /* A kapcsolat megszűnésekor a szerver is lezárja a tranzakciót. */ }
            throw;
        }

        async Task Execute(string sql, CancellationToken cancellation)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync(cancellation);
        }
        async Task<string?> ReadDefinition(CancellationToken cancellation)
        {
            const string sql = """
                SELECT pg_catalog.pg_get_functiondef(p.oid)
                FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
                WHERE p.oid = @oid AND p.prokind::text = @kind AND p.prokind IN ('f', 'p')
                  AND n.nspname = @schema AND p.proname = @name
                  AND pg_catalog.pg_get_function_identity_arguments(p.oid) = @arguments
                """;
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue("oid", NpgsqlDbType.Oid, request.Routine.Oid);
            command.Parameters.AddWithValue("kind", request.Routine.Kind);
            command.Parameters.AddWithValue("schema", request.Routine.Schema);
            command.Parameters.AddWithValue("name", request.Routine.Name);
            command.Parameters.AddWithValue("arguments", request.Routine.Arguments);
            return await command.ExecuteScalarAsync(cancellation) as string;
        }
    }
}

public sealed class RoutineCommitUncertainException(string message, Exception inner) : Exception(message, inner);
