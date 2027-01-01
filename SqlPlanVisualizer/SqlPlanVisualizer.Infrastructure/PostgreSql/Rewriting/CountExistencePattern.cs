using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A COUNT(*) és COUNT(oszlop) létezést vagy nemlétezést vizsgáló összehasonlításainak közös felismerése.</summary>
internal static class CountExistencePattern
{
    /// <summary>A 0/1 küszöböt létezésre vagy nemlétezésre fordítja; átíráskor az ismeretlen kiértékelésű szűrőkifejezéseket is kizárja.</summary>
    public static bool TryRead(A_Expr expression, out SelectStmt select, out bool negate, bool forRewrite = true)
    {
        select = null!;
        negate = false;
        string op = RewriteAst.Op(expression);
        Node? left = expression.Lexpr, right = expression.Rexpr;
        if (left?.SubLink is null && right?.SubLink is not null)
        {
            (left, right) = (right, left);
            op = RewriteAst.ReverseComparison(op);
        }
        if (left?.SubLink is not { SubLinkType: SubLinkType.ExprSublink } link || !RewriteAst.Integer(right, out int value))
            return false;
        bool exists = (value == 0 && op is ">" or "<>" or "!=") || (value == 1 && op == ">=");
        negate = (value == 0 && op is "=" or "<=") || (value == 1 && op == "<");
        if (!exists && !negate)
            return false;
        select = link.Subselect?.SelectStmt!;
        if (select is null || select.Op != SetOperation.SetopNone || select.WithClause is not null || select.IntoClause is not null ||
            select.LockingClause.Count != 0 || select.FromClause.Count == 0 || (forRewrite && RewriteAst.DirectRelations(select) is null) ||
            select.TargetList.Count != 1 || select.GroupClause.Count != 0 ||
            select.HavingClause is not null || select.LimitCount is not null || select.LimitOffset is not null ||
            select.DistinctClause.Count != 0 || select.WindowClause.Count != 0 || select.SortClause.Count != 0)
            return false;
        var function = select.TargetList[0].ResTarget?.Val?.FuncCall;
        if (function is null || RewriteAst.GetFunctionName(function) != "count" || !CountArgumentIsLocal(function, select) ||
            function.FuncVariadic || function.AggDistinct || function.AggWithinGroup || function.AggOrder.Count != 0 || function.AggFilter is not null || function.Over is not null)
            return false;
        // A korai leállás miatt ne írjunk át függvényhívásos vagy további allekérdezést tartalmazó szűrést.
        return !forRewrite || !select.FromClause.Append(select.WhereClause).Where(n => n is not null)
            .Any(n => RewriteAst.Contains(n, x => x is FuncCall or SubLink || x is TypeCast cast && !RewriteAst.ParameterTypeCast(cast)));
    }
    /// <summary>COUNT(oszlop) esetén minősített helyi hivatkozást követel, hogy ne változzon az aggregálás szintje.</summary>
    private static bool CountArgumentIsLocal(FuncCall function, SelectStmt select)
    {
        if (function.AggStar) return function.Args.Count == 0;
        if (function.Args.Count != 1 || !RewriteAst.IsColumnReference(function.Args[0]) || RewriteAst.DirectRelations(select) is not { } relations) return false;
        var parts = function.Args[0].ColumnRef.Fields.Select(f => f.String.Sval).ToArray();
        // A külső oszlopot számoló aggregátum másik lekérdezési szinthez tartozhat.
        // A séma nélküli, minősítetlen oszlopot ezért itt nem találgatjuk.
        return relations.Count(r => parts.Length == 2 && parts[0] == (r.Alias?.Aliasname ?? r.Relname) ||
            parts.Length == 3 && r.Alias is null && parts[0] == r.Schemaname && parts[1] == r.Relname) == 1;
    }

}
