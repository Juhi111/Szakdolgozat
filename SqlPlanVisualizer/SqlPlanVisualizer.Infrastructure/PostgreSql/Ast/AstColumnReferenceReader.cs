using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

public static class AstColumnReferenceReader
{
    /// <summary>A név utolsó eleme az oszlop, az előtte állók a minősítő. Csillagos hivatkozást nem fogad el.</summary>
    public static bool TryRead(ColumnRef column, out string columnName, out string? qualifier)
    {
        ArgumentNullException.ThrowIfNull(column);
        columnName = string.Empty;
        qualifier = null;
        if (column.Fields.Count == 0 || column.Fields.Any(field => field.String is null)) return false;

        columnName = column.Fields[^1].String.Sval;
        if (column.Fields.Count > 1)
            qualifier = string.Join(".", column.Fields.Take(column.Fields.Count - 1).Select(field => field.String.Sval));
        return true;
    }
}
