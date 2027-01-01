using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A nem NULL egész konstans számlálását COUNT(*) alakra egyszerűsíti.</summary>
public sealed class CountConstantRewriteRule : StructuralRewriteRule
{
    public const string Id = "COUNT_CONSTANT_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Konstans számlálása helyett COUNT(*)";
    protected override string Explanation => "A nem NULL konstans minden bemeneti sornál számít, ezért a COUNT(*) ugyanazt a sorszámot adja. A FILTER és az ablak meghatározása változatlan.";
    /// <summary>A szokásos COUNT egész literálos argumentumát cseréli; FILTER és ablak megmarad.</summary>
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
