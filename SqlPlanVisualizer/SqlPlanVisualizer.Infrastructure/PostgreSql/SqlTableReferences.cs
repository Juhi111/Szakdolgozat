using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>A parser táblahivatkozásai, a 2.1-es API CTE-láthatóságának pontosításával.</summary>
internal static class SqlTableReferences
{
    /// <summary>A parser táblahivatkozásait CTE-láthatósággal egészíti ki, külön kezelve a rekurzív és az egymásra épülő CTE-ket.</summary>
    internal static IReadOnlyList<TableReference> Read(ParseResult document)
    {
        var tables = document.GetReferences().Tables;
        if (!tables.Any(table => table.IsCte)) return tables;
        // A parser minden környező WITH-nevet láthatónak tekint. Nem rekurzív WITH-ben
        // a CTE saját törzse csak a korábban felsorolt testvéreit és a külső CTE-ket látja.
        var visible = new HashSet<RangeVar>(ReferenceEqualityComparer.Instance);
        foreach (var visit in document.Walk())
        {
            if (visit.Node is not RangeVar { Schemaname.Length: 0 } relation) continue;
            foreach (var ancestor in visit.Ancestors)
            {
                var with = ancestor switch
                {
                    SelectStmt select => select.WithClause,
                    InsertStmt insert => insert.WithClause,
                    UpdateStmt update => update.WithClause,
                    DeleteStmt delete => delete.WithClause,
                    MergeStmt merge => merge.WithClause,
                    _ => null
                };
                if (with is null) continue;
                foreach (var item in with.Ctes)
                {
                    var cte = item.CommonTableExpr;
                    if (!with.Recursive && visit.Ancestors.Any(parent => ReferenceEquals(parent, cte))) break;
                    if (cte.Ctename == relation.Relname) visible.Add(relation);
                }
            }
        }
        return tables.Select(table => table with { IsCte = visible.Contains(table.Node) }).ToArray();
    }

    internal static IReadOnlyList<DatabaseTableReference> PhysicalTables(ParseResult document) => Read(document)
        .Where(table => !table.IsCte && string.IsNullOrEmpty(table.Node.Catalogname))
        .Select(table => new DatabaseTableReference(table.Schema, table.Name)).Distinct().ToArray();

    internal static HashSet<RangeVar> CteRelations(ParseResult document) =>
        new(Read(document).Where(table => table.IsCte).Select(table => table.Node), ReferenceEqualityComparer.Instance);
}
