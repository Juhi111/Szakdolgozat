using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql
{
    public sealed class PostgreSqlExplainService : IDatabaseExplainService
    {
        private readonly ExplainQueryValidator _validator = new();

        /// <summary>
        /// Becsült végrehajtási tervet kér le.
        /// </summary>
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        {
            return GetPlanAsync(options, password, sql, false, cancellationToken);
        }

        /// <summary>
        /// Végrehajtja a lekérdezést, és visszaadja a mért végrehajtási tervet.
        /// </summary>
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        {
            return GetPlanAsync(options, password, sql, true, cancellationToken);
        }

        /// <summary>Ellenőrzött SELECT-hez kér JSON-tervet; az ANALYZE ág futtatja is a lekérdezést, a tranzakció végén visszagörget.</summary>
        private async Task<string> GetPlanAsync(DatabaseConnectionOptions options, string password, string sql, bool analyze, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(password);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.Schema);

            cancellationToken.ThrowIfCancellationRequested();
            _validator.Validate(sql);

            string schema = options.Schema;
            string connectionString = PostgreSqlConnectionStringFactory.Create(options, password);

            await using var connection = await PostgreSqlConnectionStringFactory.OpenAsync(connectionString, cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

            await PostgreSqlSessionSetup.ConfigureReadOnlyAsync(connection, transaction, cancellationToken);

            await PostgreSqlSessionSetup.SetSearchPathAsync(schema, connection, transaction, cancellationToken, requireUsage: true);

            string explainPrefix = analyze ? "EXPLAIN (ANALYZE, BUFFERS, VERBOSE, SETTINGS, FORMAT JSON)" : "EXPLAIN (VERBOSE, FORMAT JSON)";

            string explainSql = explainPrefix + "\n" + sql;

            await using var explainCommand = new NpgsqlCommand(explainSql, connection, transaction);
            var result = await explainCommand.ExecuteScalarAsync(cancellationToken);

            if (result is not string json || string.IsNullOrWhiteSpace(json))
                throw new InvalidOperationException("A tervlekérés nem adott vissza EXPLAIN JSON-t.");

            await transaction.RollbackAsync(cancellationToken);

            return json;
        }
    }
}
