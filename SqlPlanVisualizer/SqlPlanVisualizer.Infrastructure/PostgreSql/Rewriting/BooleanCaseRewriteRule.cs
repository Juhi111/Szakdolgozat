using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A logikai oszlopot 1/0 értékké alakító CASE szűrésének egyszerűsítése.</summary>
public sealed class BooleanCaseRewriteRule : PredicateRewriteRule
{
    protected override string RuleId => "BOOLEAN_CASE_REWRITE";
    protected override string Title => "Logikai feltétel egyszerűsítése CASE helyett";
    protected override string Explanation => "Az 1/0 értéket előállító CASE helyett közvetlenül vizsgáljuk, hogy a logikai oszlop igaz-e. A NULL érték kezelése megmarad.";
    protected override string Preconditions => "Egyetlen logikai oszlopot vizsgáló, 1/0 vagy 0/1 ágú CASE egyenlősége 0-val vagy 1-gyel; a NULL az ELSE ágba kerül.";
    /// <summary>Az ELSE-be kerülő NULL miatt IS TRUE vagy IS NOT TRUE feltételt épít egyszerű tagadás helyett.</summary>
    protected override Node? Rewrite(Node predicate)
    {
        if (predicate.AExpr is not { } e || RewriteAst.Op(e) != "=")
            return null;
        Node left = e.Lexpr, right = e.Rexpr;
        if (right?.CaseExpr is not null)
            (left, right) = (right, left);
        if (!RewriteAst.Integer(right, out int expected) || expected is not (0 or 1) || left?.CaseExpr is not { Arg: null } c ||
            c.Args.Count != 1 || c.Args[0].CaseWhen is not { } when || !RewriteAst.IsColumnReference(when.Expr) ||
            !RewriteAst.Integer(when.Result, out int yes) || yes is not (0 or 1) || !RewriteAst.Integer(c.Defresult, out int no) || no is not (0 or 1) || yes == no)
            return null;
        return PgAst.Expression($"{when.Expr.Deparse().GetValueOrThrow()} {(expected == yes ? "IS TRUE" : "IS NOT TRUE")}");
    }
}
