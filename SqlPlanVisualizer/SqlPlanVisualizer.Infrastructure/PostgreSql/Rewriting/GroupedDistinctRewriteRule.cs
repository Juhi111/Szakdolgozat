using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class GroupedDistinctRewriteRule : StructuralRewriteRule
{
    public const string Id = "GROUPED_DISTINCT_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "A csoportosítás már biztosítja az egyediséget";
    protected override string Explanation => "Minden csoportosító oszlop szerepel a kimenetben, így a csoportok már különböző eredménysorokat adnak. A DISTINCT elhagyható.";
    protected override bool Rewrite(ParseResult parsed)
    {
        bool changed = false;
        foreach (var s in RewriteAst.QueryScopes(parsed))
        {
            if (s.DistinctClause.Count != 1 || s.DistinctClause[0].NodeCase != Node.NodeOneofCase.None || s.GroupClause.Count == 0 ||
                !s.GroupClause.All(g => RewriteAst.Column(g) && s.TargetList.Any(t => RewriteAst.SameColumn(g, t.ResTarget?.Val))) ||
                !s.TargetList.All(t => t.ResTarget?.Val is { } v && (RewriteAst.Column(v) || v.FuncCall is { Over: null } f &&
                    RewriteAst.Name(f) is "count" or "sum" or "avg" or "min" or "max" or "bool_and" or "bool_or")) ||
                RewriteAst.Contains(s, n => n is SubLink or RangeFunction || n is FuncCall f &&
                    (f.Over is not null || RewriteAst.Name(f) is not ("count" or "sum" or "avg" or "min" or "max" or "bool_and" or "bool_or")))) continue;
            s.DistinctClause.Clear();
            changed = true;
        }
        return changed;
    }
}
