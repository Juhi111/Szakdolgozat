using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Aktív wildcard nélküli LIKE/NOT LIKE mintából állít elő közvetlen összehasonlítást.</summary>
public sealed class LikeLiteralRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "LIKE_LITERAL_REWRITE";
    protected override string Title => "Wildcard nélküli LIKE egyszerűsítése";
    protected override string Explanation => "A LIKE/NOT LIKE nem tartalmazott aktív wildcardot. Az escape-karaktereket feloldva egyenlőségi vagy nemegyenlőségi összehasonlítást készítettünk. Ez elsősorban olvashatósági egyszerűsítés.";
    protected override string Preconditions => "Csak beépített text/varchar oszlopon, a LIKE és az összehasonlítás azonos kollációs viselkedése mellett használd. A char(n), citext és egyéni típusok nincsenek igazolva. ILIKE-ot nem alakítunk egyenlőséggé.";
    private static bool SupportedOperand(Node node) => RewriteAst.IsColumnReference(node) ||
        node.FuncCall is { } f && RewriteAst.GetFunctionName(f) is "lower" or "upper" && f.Args.Count == 1 &&
        RewriteAst.IsColumnReference(f.Args[0]) && f.Over is null && f.AggFilter is null && !f.AggDistinct && f.AggOrder.Count == 0;

    /// <summary>Az escape-ek feloldása után a tényleges literált használja az új egyenlőségi feltételben.</summary>
    protected override Node? Rewrite(Node predicate)
    {
        var e = predicate.AExpr;
        if (e?.Kind != A_Expr_Kind.AexprLike || e.Name.Count != 1 || !SupportedOperand(e.Lexpr))
            return null;
        string? op = e.Name[0].String?.Sval;
        if (op is not ("~~" or "!~~"))
            return null;
        var pattern = LikePattern.Read(e.Rexpr);
        if (pattern is null || pattern.HasWildcard) return null;
        var constant = new Node { AConst = new A_Const { Sval = new PgSqlParser.String { Sval = pattern.Literal } } };
        return PgAst.Op(op == "~~" ? "=" : "<>", e.Lexpr.Clone(), constant).AsNode();
    }
}
