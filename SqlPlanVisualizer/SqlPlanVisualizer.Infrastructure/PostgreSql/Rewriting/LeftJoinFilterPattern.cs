using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A LEFT JOIN jobb oldalát kizáró WHERE feltételek közös felismerése.</summary>
internal static class LeftJoinFilterPattern
{
    /// <summary>A jobb tábla minősített oszlopán lévő, AND-tagként értelmezhető konstans összehasonlításokat adja vissza.</summary>
    internal static IEnumerable<(Node Column, A_Expr Comparison)> Read(SelectStmt select)
    {
        if (!TryReadJoin(select, out var join)) yield break;
        string alias = join.Rarg.RangeVar.Alias?.Aliasname ?? join.Rarg.RangeVar.Relname;
        foreach (var node in RewriteAst.Conjuncts(select.WhereClause))
        {
            if (node.AExpr is not { } e || RewriteAst.Op(e) is not ("=" or "<>" or "<" or ">" or "<=" or ">=")) continue;
            Node? column = RewriteAst.IsColumnReference(e.Lexpr) && e.Rexpr is not null && RewriteAst.Literal(e.Rexpr) ? e.Lexpr :
                RewriteAst.IsColumnReference(e.Rexpr) && e.Lexpr is not null && RewriteAst.Literal(e.Lexpr) ? e.Rexpr : null;
            if (column?.ColumnRef is { Fields.Count: 2 } c && c.Fields[0].String.Sval == alias) yield return (column, e);
        }
    }
    /// <summary>Csak két egyértelmű közvetlen táblát összekapcsoló LEFT JOIN-t fogad el, USING és NATURAL nélkül.</summary>
    internal static bool TryReadJoin(SelectStmt select, out JoinExpr join)
    {
        join = null!;
        if (select.WithClause is not null || select.FromClause.Count != 1 ||
            select.FromClause[0].JoinExpr is not { Jointype: JoinType.JoinLeft, Alias: null, IsNatural: false, UsingClause.Count: 0 } candidate ||
            candidate.Larg?.RangeVar is not { } left || candidate.Rarg?.RangeVar is not { } right ||
            left.Alias?.Colnames.Count > 0 || right.Alias?.Colnames.Count > 0 ||
            (left.Alias?.Aliasname ?? left.Relname) == (right.Alias?.Aliasname ?? right.Relname)) return false;
        join = candidate;
        return true;
    }

}
