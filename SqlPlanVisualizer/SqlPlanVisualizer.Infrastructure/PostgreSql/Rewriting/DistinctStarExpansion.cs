using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A csillagokat csak a teljes, sorrendezett katalógusbeli oszloplistából bontja ki, részleges jogosultsági listából nem.</summary>
internal static class DistinctStarExpansion
{
    public static bool Expand(SelectStmt query, IReadOnlyList<DatabaseTableMetadata> tables, HashSet<string> ctes)
    {
        var relations = RewriteAst.DirectRelations(query);
        if (relations is null)
            return false; // A USING/NATURAL és a származtatott kimenet oszlopszerkezetét külön kell feloldani.
        var expanded = new List<Node>();
        foreach (var target in query.TargetList)
        {
            if (target.ResTarget is not { } resultTarget || resultTarget.Val?.ColumnRef?.Fields is not { } fields ||
                fields.Count == 0 || fields[^1].AStar is null)
            {
                expanded.Add(target);
                continue;
            }
            if (!string.IsNullOrEmpty(resultTarget.Name) || fields.Count > 3)
                return false;
            var selected = fields.Count == 1 ? relations : relations.Where(r =>
                fields.Count == 2 && fields[0].String?.Sval == (r.Alias?.Aliasname ?? r.Relname) ||
                fields.Count == 3 && r.Alias is null && fields[0].String?.Sval == r.Schemaname && fields[1].String?.Sval == r.Relname).ToList();
            if (selected.Count == 0 || fields.Count > 1 && selected.Count != 1)
                return false;
            foreach (var relation in selected)
            {
                if (!string.IsNullOrEmpty(relation.Catalogname) ||
                    string.IsNullOrEmpty(relation.Schemaname) && ctes.Contains(relation.Relname))
                    return false;
                var matches = tables.Where(t => t.Table == relation.Relname &&
                    (string.IsNullOrEmpty(relation.Schemaname) || t.Schema == relation.Schemaname)).ToArray();
                if (matches.Length != 1 || matches[0].TotalColumnCount is not > 0 || matches[0].TotalColumnCount != matches[0].Columns.Count)
                    return false;
                foreach (var column in matches[0].Columns)
                {
                    var expr = RewriteAst.Parse($"SELECT {Quote(relation.Alias?.Aliasname ?? relation.Relname)}.{Quote(column.Name)}").Stmts[0].Stmt.SelectStmt.TargetList[0];
                    expanded.Add(expr);
                }
            }
        }
        query.TargetList.Clear();
        query.TargetList.Add(expanded);
        return true;
    }
    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
}
