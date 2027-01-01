using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Az egyelemű IN/NOT IN listát a háromértékű logikát megőrző összehasonlításra cseréli.</summary>
public sealed class SingletonInRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "SINGLETON_IN_REWRITE";
    protected override string Title => "Egyelemű IN-lista egyszerűsítése";
    protected override string Explanation => "Az egyelemű IN-listát =, a NOT IN-listát <> összehasonlításra cseréltük. Ez olvashatósági egyszerűsítés, nem önmagában teljesítményhiba.";
    protected override string Preconditions => "Egyetlen literál (NULL is), paraméter vagy ezek explicit típuskonverziója és egyszerű oszlop. A háromértékű logika megmarad. Allekérdezést, tömböt, függvényt és sorértéket nem írunk át.";
    /// <summary>A lista egyetlen egyszerű értékét használja közvetlenül; NULL-nál sem vált IS NULL vizsgálatra.</summary>
    protected override Node? Rewrite(Node predicate)
    {
        var e = predicate.AExpr;
        if (e?.Kind != A_Expr_Kind.AexprIn || e.Name.Count != 1 ||
            e.Name[0].String?.Sval is not ("=" or "<>") || !RewriteAst.IsColumnReference(e.Lexpr) ||
            e.Rexpr?.List?.Items.Count != 1)
            return null;
        var value = e.Rexpr.List.Items[0];
        bool SimpleValue(Node n) => n.AConst is not null || n.ParamRef is not null ||
            n.TypeCast is { } cast && (cast.Arg.AConst is not null || cast.Arg.ParamRef is not null);
        return SimpleValue(value) ? PgAst.Op(e.Name[0].String.Sval, e.Lexpr.Clone(), value.Clone()).AsNode() : null;
    }
}
