using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql
{
    public sealed class PostgreSqlConnectionService : IDatabaseConnectionService
    {
        /// <summary>Kapcsolódás után a tényleges adatbázis nevét kéri le; üzleti adatot nem olvas.</summary>
        public async Task<DatabaseConnectionInfo> TestConnectionAsync(DatabaseConnectionOptions options, string password, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string connectionString = PostgreSqlConnectionStringFactory.Create(options, password);

            await using var connection = await PostgreSqlConnectionStringFactory.OpenAsync(connectionString, cancellationToken);

            const string sql = "SELECT current_database();";

            await using var command = new NpgsqlCommand(sql, connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("A kapcsolatteszt nem adott vissza szerveradatokat.");

            return new DatabaseConnectionInfo
            {
                DatabaseName = reader.GetString(0)
            };
        }
    }
}
