using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class ExistsSimplificationRewriteRule : StructuralRewriteRule
{
    public const string Id = "EXISTS_SIMPLIFICATION_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Fölösleges elemek elhagyása a létezésvizsgálatból";
    protected override string Explanation => "Az EXISTS csak azt vizsgálja, van-e sor. A támogatott egyszerű SELECT-ben elhagyjuk a DISTINCT-et, a rendezést és a pozitív konstans LIMIT-et; a kimenetet SELECT 1-re egyszerűsítjük.";
    protected override bool Rewrite(ParseResult parsed)
    {
        bool changed = false;
        foreach (var link in parsed.Descendants<SubLink>().Where(l => l.SubLinkType == SubLinkType.ExistsSublink))
        {
            if (link.Subselect?.SelectStmt is not { } s || s.Op != SetOperation.SetopNone || s.WithClause is not null ||
                s.FromClause.Count == 0 || RewriteAst.DirectRelations(s) is null || s.GroupClause.Count != 0 || s.HavingClause is not null ||
                s.WindowClause.Count != 0 || s.LimitOffset is not null || s.DistinctClause.Any(n => n.NodeCase != Node.NodeOneofCase.None) ||
                s.LimitCount is not null && (!RewriteAst.Integer(s.LimitCount, out int limit) || limit <= 0) ||
                s.SortClause.Any(n => n.SortBy is not { UseOp.Count: 0 } sort || !RewriteAst.Column(sort.Node)) ||
                !s.TargetList.All(t => t.ResTarget?.Val is { } v && (RewriteAst.Column(v) || v.ColumnRef?.Fields.LastOrDefault()?.AStar is not null || v.AConst is not null)) ||
                RewriteAst.Contains(s, n => n is FuncCall or SubLink || n is TypeCast cast && !RewriteAst.ParameterTypeCast(cast))) continue;
            bool simple = s.TargetList.Count == 1 && RewriteAst.Integer(s.TargetList[0].ResTarget.Val, out int one) && one == 1;
            if (simple && s.DistinctClause.Count == 0 && s.SortClause.Count == 0 && s.LimitCount is null) continue;
            s.TargetList.Clear();
            s.TargetList.Add(PgAst.Target(PgAst.Const(1)).AsNode());
            s.DistinctClause.Clear(); s.SortClause.Clear(); s.LimitCount = null; s.LimitOption = LimitOption.Default;
            changed = true;
        }
        return changed;
    }
}
