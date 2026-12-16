namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

internal static class PostgreSqlIdentifier
{
    internal static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
}
