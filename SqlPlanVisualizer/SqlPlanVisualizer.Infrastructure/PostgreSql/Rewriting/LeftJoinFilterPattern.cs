using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

internal static class LeftJoinFilterPattern
{
    internal static IEnumerable<(Node Column, A_Expr Comparison)> Read(SelectStmt select)
    {
        if (select.WithClause is not null || select.FromClause.Count != 1 ||
            select.FromClause[0].JoinExpr is not { Jointype: JoinType.JoinLeft, Alias: null, IsNatural: false, UsingClause.Count: 0 } join ||
            join.Larg?.RangeVar is not { } left || join.Rarg?.RangeVar is not { } right ||
            left.Alias?.Colnames.Count > 0 || right.Alias?.Colnames.Count > 0) yield break;
        string alias = right.Alias?.Aliasname ?? right.Relname;
        if (alias == (left.Alias?.Aliasname ?? left.Relname)) yield break;
        foreach (var node in RewriteAst.Conjuncts(select.WhereClause))
        {
            if (node.AExpr is not { } e || RewriteAst.Op(e) is not ("=" or "<>" or "<" or ">" or "<=" or ">=")) continue;
            Node? column = RewriteAst.Column(e.Lexpr) && e.Rexpr is not null && RewriteAst.Literal(e.Rexpr) ? e.Lexpr :
                RewriteAst.Column(e.Rexpr) && e.Lexpr is not null && RewriteAst.Literal(e.Lexpr) ? e.Rexpr : null;
            if (column?.ColumnRef is { Fields.Count: 2 } c && c.Fields[0].String.Sval == alias) yield return (column, e);
        }
    }
}
