using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class CountConstantRewriteRule : StructuralRewriteRule
{
    public const string Id = "COUNT_CONSTANT_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Konstans számlálása helyett COUNT(*)";
    protected override string Explanation => "A nem NULL konstans minden bemeneti sornál számít, ezért a COUNT(*) ugyanazt a sorszámot adja. A FILTER és az ablak meghatározása változatlan.";
    protected override bool Rewrite(ParseResult parsed)
    {
        bool changed = false;
        foreach (var f in parsed.Descendants<FuncCall>())
        {
            if (RewriteAst.GetFunctionName(f) != "count" || f.AggStar || f.AggDistinct || f.FuncVariadic || f.AggWithinGroup ||
                f.AggOrder.Count != 0 || f.Args.Count != 1 || f.Args[0].AConst is not { Isnull: false } literal || literal.Ival is null) continue;
            f.Args.Clear(); f.AggStar = true;
            changed = true;
        }
        return changed;
    }
}
