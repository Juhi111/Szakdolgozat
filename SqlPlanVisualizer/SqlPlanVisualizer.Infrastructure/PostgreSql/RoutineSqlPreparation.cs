using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>A feldolgozott PostgreSQL-szintaxisfa közös SQL-előállítója.</summary>
internal static class RoutineSqlPreparation
{
    internal static string Deparse(ParseResult parsed)
    {
        var result = Parser.Deparse(parsed);
        if (result.Error is not null || result.Value is null) throw new InvalidOperationException("Az SQL előállítása nem sikerült.");
        return result.Value;
    }
}
