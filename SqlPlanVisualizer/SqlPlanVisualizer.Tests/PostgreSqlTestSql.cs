using Npgsql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

internal static class PostgreSqlTestSql
{
    internal static async Task ExecuteTestSqlAsync(this NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    // Mindkét irány és az ismétlődések száma is számít, nem csak a különböző értékek halmaza.
    internal static string RowDifferenceSql(string original, string rewritten) =>
        $"SELECT count(*) FROM ((({original}) EXCEPT ALL ({rewritten})) UNION ALL (({rewritten}) EXCEPT ALL ({original}))) differences";

    internal static async Task AssertEquivalentRowsAsync(this NpgsqlConnection connection, string original, string rewritten, NpgsqlTransaction? transaction = null)
    {
        await using var command = new NpgsqlCommand(RowDifferenceSql(original, rewritten), connection, transaction);
        long differences = (long)(await command.ExecuteScalarAsync())!;
        Assert.True(differences == 0, $"Different results ({differences} rows):\n{original}\n{rewritten}");
    }
}
