using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A feltételes aggregátum CASE ágát helyezi át az aggregátum FILTER feltételébe.</summary>
public sealed class AggregateFilterRewriteRule : StructuralRewriteRule
{
    public const string Id = "AGGREGATE_FILTER_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Feltételes összesítés FILTER-rel";
    protected override string Explanation => "A CASE által NULL-ra cserélt sorokat közvetlenül a FILTER zárja ki az összesítésből. Üres bemenetnél a COUNT továbbra is 0, a többi támogatott összesítés NULL.";
    /// <summary>Csak egyágú, NULL-t adó ELSE mellett mozgatja a CASE feltételét az összesítő szűrésébe.</summary>
    protected override bool Rewrite(ParseResult parsed)
    {
        bool changed = false;
        foreach (var f in parsed.Descendants<FuncCall>())
        {
            if (RewriteAst.GetFunctionName(f) is not ("count" or "sum" or "avg" or "min" or "max" or "bool_and" or "bool_or") ||
                f.Over is not null || f.AggFilter is not null || f.AggOrder.Count != 0 || f.AggWithinGroup || f.FuncVariadic ||
                f.Args.Count != 1 || f.Args[0].CaseExpr is not { Arg: null, Args.Count: 1 } c ||
                c.Defresult is not null && c.Defresult.AConst is not { Isnull: true } ||
                c.Args[0].CaseWhen is not { } branch ||
                !(RewriteAst.IsColumnReference(branch.Result) || RewriteAst.Integer(branch.Result, out _)) ||
                RewriteAst.Contains(branch.Expr, n => n is FuncCall or SubLink)) continue;
            f.Args[0] = branch.Result.Clone();
            f.AggFilter = branch.Expr.Clone();
            changed = true;
        }
        return changed;
    }
}
