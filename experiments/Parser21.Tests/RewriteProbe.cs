using PgSqlParser;

namespace Parser21.Tests;

// Elkülönített API-próba: csak egyszerű SELECT WHERE feltételek, nem éles átíró motor.
internal static class RewriteProbe
{
    public static string Rewrite(string sql)
    {
        var tree = Parser.Parse(sql).GetValueOrThrow();
        if (tree.Stmts.Count != 1 || tree.Stmts[0].Stmt.SelectStmt is not { WhereClause: not null } select ||
            tree.Descendants<SubLink>().Any() || select.IntoClause is not null || select.LockingClause.Count > 0)
            return sql;
        // A Rewrite a gyökér alatti csomópontokat látogatja, ezért a WHERE kap egy tartót.
        var holder = new SelectStmt { WhereClause = select.WhereClause };
        holder.Rewrite(visit =>
        {
            if (visit.Node is not A_Expr { Kind: A_Expr_Kind.AexprIn } e ||
                e.Name.Count != 1 || e.Name[0].String?.Sval is not ("=" or "<>") ||
                e.Lexpr?.ColumnRef is not { } column || column.Fields.Any(n => n.String is null) ||
                e.Rexpr?.List is not { } list)
                return NodeEdit.Keep;
            var values = list.Items;
            if (values.Count == 1 && Simple(values[0]))
                return NodeEdit.ReplaceWith(Ast.Op(e.Name[0].String.Sval, e.Lexpr.Clone(), values[0].Clone()));
            // Az éles szabályhoz hasonlóan csak homogén, nem NULL literálokat vonunk össze.
            if (values.Count < 2 || !(values.All(n => n.AConst is { Isnull: false, Ival: not null }) ||
                values.All(n => n.AConst is { Isnull: false, Sval: not null }))) return NodeEdit.Keep;
            var unique = values.DistinctBy(n => n.Deparse().GetValueOrThrow()).ToArray();
            if (unique.Length == values.Count) return NodeEdit.Keep;
            var copy = e.Clone();
            copy.Rexpr.List.Items.Clear();
            copy.Rexpr.List.Items.Add(unique.Select(n => n.Clone()));
            return NodeEdit.ReplaceWith(copy);
        });
        select.WhereClause = holder.WhereClause;
        return tree.Deparse().GetValueOrThrow();
    }

    private static bool Simple(Node n) => n.AConst is not null || n.ParamRef is not null ||
        n.TypeCast is { } cast && (cast.Arg.AConst is not null || cast.Arg.ParamRef is not null);
}
