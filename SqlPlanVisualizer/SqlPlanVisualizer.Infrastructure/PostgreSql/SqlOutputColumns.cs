using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>A parser oszlopnevei a szerververziótól függő implicit nevek kizárásával.</summary>
internal static class SqlOutputColumns
{
    /// <summary>A kimeneti oszlopneveket a parserből olvassa; a verziófüggő implicit EXTRACT-nevet ismeretlenül hagyja.</summary>
    internal static IReadOnlyList<OutputColumn> Read(SelectStmt select)
    {
        // Halmazműveletnél az első ág adja az oszlopneveket és az explicit aliasokat is.
        while (select.Op != SetOperation.SetopNone && select.Larg is not null) select = select.Larg;
        return select.GetOutputColumns().Select((column, index) =>
        {
            bool explicitAlias = index < select.TargetList.Count && select.TargetList[index].ResTarget.Name.Length > 0;
            // Régebbi szerveren az EXTRACT neve date_part lehet. Cast és allekérdezés is örökölheti ezt.
            // Egy extract nevű oszlop vagy explicit alias viszont nem függ a szerververziótól.
            return !explicitAlias && column.Name == "extract" && column.Expression is not ColumnRef
                ? column with { Name = null } : column;
        }).ToArray();
    }
}
