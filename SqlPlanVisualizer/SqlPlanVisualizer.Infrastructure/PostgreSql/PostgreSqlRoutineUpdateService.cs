using System.Data;
using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Egy előnézetben megmutatott rutin cseréje, egyetlen rövid tranzakcióban.</summary>
public sealed class PostgreSqlRoutineUpdateService : IRoutineUpdateService
{
    private const int AdvisoryLockNamespace = 1936747569;
    private const int StatementTimeoutSeconds = 10;
    private const int LockTimeoutSeconds = 5;
    private static readonly TimeSpan RollbackTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Friss ellenőrzés után tranzakcióban cseréli a rutint, visszaolvassa az eredményt, és csak egyező definíciót véglegesít.</summary>
    public async Task ApplyAsync(DatabaseConnectionOptions options, string password, RoutineUpdateRequest request, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var snapshot = options.Copy();
        if (request.RequiresRelationalMetadata)
        {
            var expected = await new MetadataRewritePreparationService(new PostgreSqlIndexMetadataService())
                .PrepareRoutineAsync(new(request.Routine, request.OriginalDefinition), new(), snapshot, password, token);
            if (!expected.HasChanges || expected.ReplacementDefinition != request.ReplacementDefinition)
                throw new InvalidOperationException("A rutin módosítása a friss táblaadatokkal már nem igazolható. Készíts új elemzést és mérést.");
        }
        else RoutineOptimizationPlanner.ValidateUpdate(request);
        await using var connection = await PostgreSqlConnectionStringFactory.OpenAsync(PostgreSqlConnectionStringFactory.Create(snapshot, password), token);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            await Execute($"SET LOCAL statement_timeout = '{StatementTimeoutSeconds}s'; SET LOCAL lock_timeout = '{LockTimeoutSeconds}s'; SET LOCAL check_function_bodies = on", token);
            // Az alkalmazás párhuzamos mentéseit sorosítja. Külső DDL nem köteles ezt az advisory lockot használni.
            await using (var guard = new NpgsqlCommand("SELECT pg_catalog.pg_advisory_xact_lock(@namespace, @oid)", connection, transaction))
            {
                guard.Parameters.AddWithValue("namespace", AdvisoryLockNamespace);
                guard.Parameters.AddWithValue("oid", unchecked((int)request.Routine.Oid));
                await guard.ExecuteNonQueryAsync(token);
            }
            string? current = await PostgreSqlRoutineCatalogService.ReadDefinitionAsync(connection, transaction, request.Routine, token);
            if (current != request.OriginalDefinition)
                throw new InvalidOperationException("A rutin az elemzés óta megváltozott vagy megszűnt. Töltsd be újra, majd ismételd meg az elemzést és az ellenőrzést.");
            // A katalógusolvasás után a rutintörzs neveit ismét a kijelölt sémában oldjuk fel.
            await PostgreSqlSessionSetup.SetSearchPathAsync(snapshot.Schema, connection, transaction, token);
            await Execute(request.ReplacementDefinition, token);
            string? updated = await PostgreSqlRoutineCatalogService.ReadDefinitionAsync(connection, transaction, request.Routine, token);
            if (updated is null || !RoutineOptimizationPlanner.DefinitionsMatch(updated, request.ReplacementDefinition))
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
            using var rollback = new CancellationTokenSource(RollbackTimeout);
            try { await transaction.RollbackAsync(rollback.Token); } catch { /* A kapcsolat megszűnésekor a szerver is lezárja a tranzakciót. */ }
            throw;
        }

        async Task Execute(string sql, CancellationToken cancellation)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync(cancellation);
        }
    }
}

public sealed class RoutineCommitUncertainException(string message, Exception inner) : Exception(message, inner);
