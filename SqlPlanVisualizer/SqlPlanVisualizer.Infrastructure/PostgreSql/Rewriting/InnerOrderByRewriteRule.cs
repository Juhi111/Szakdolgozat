using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class InnerOrderByRewriteRule : StructuralRewriteRule
{
    public const string Id = "INNER_ORDER_BY_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Nem használt belső rendezés elhagyása";
    protected override string Explanation => "A létezésvizsgálat, illetve a kizárólag COUNT, MIN vagy MAX értéket kérő külső összesítés nem használja a belső sorok sorrendjét. LIMIT, OFFSET, DISTINCT ON és ablakfüggvény mellett a rendezést megtartjuk.";
    protected override bool Rewrite(ParseResult parsed)
    {
        bool changed = false;
        bool Clear(SelectStmt? q)
        {
            if (q is null || q.SortClause.Count == 0 || q.LimitCount is not null || q.LimitOffset is not null ||
                q.DistinctClause.Count > 0 || q.WindowClause.Count > 0 ||
                q.SortClause.Any(n => n.SortBy is not { } s || s.UseOp.Count > 0 || !RewriteAst.Column(s.Node)) ||
                RewriteAst.Contains(q, n => n is FuncCall or SubLink or RangeFunction)) return false;
            q.SortClause.Clear();
            return true;
        }
        foreach (var link in parsed.Descendants<SubLink>().Where(l => l.SubLinkType == SubLinkType.ExistsSublink))
            changed |= Clear(link.Subselect?.SelectStmt);
        foreach (var q in RewriteAst.QueryScopes(parsed))
        {
            if (q.FromClause.Count != 1 || q.FromClause[0].RangeSubselect is not { Lateral: false } input ||
                q.WhereClause is not null || q.HavingClause is not null || q.GroupClause.Count > 0 || q.TargetList.Count == 0 ||
                !q.TargetList.All(t => t.ResTarget?.Val?.FuncCall is { Over: null, AggFilter: null, AggOrder.Count: 0 } f &&
                    RewriteAst.Name(f) is "count" or "min" or "max" &&
                    (f.AggStar || f.Args.Count == 1 && RewriteAst.Column(f.Args[0])))) continue;
            changed |= Clear(input.Subquery?.SelectStmt);
        }
        return changed;
    }
}
