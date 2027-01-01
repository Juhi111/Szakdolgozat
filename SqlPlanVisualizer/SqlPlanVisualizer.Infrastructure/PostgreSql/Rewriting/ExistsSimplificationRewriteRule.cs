using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A támogatott EXISTS belsejéből elhagyja a létezést nem befolyásoló elemeket.</summary>
public sealed class ExistsSimplificationRewriteRule : StructuralRewriteRule
{
    public const string Id = "EXISTS_SIMPLIFICATION_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Fölösleges elemek elhagyása a létezésvizsgálatból";
    protected override string Explanation => "Az EXISTS csak azt vizsgálja, van-e sor. A támogatott egyszerű SELECT-ben elhagyjuk a DISTINCT-et, a rendezést és a pozitív konstans LIMIT-et; a kimenetet SELECT 1-re egyszerűsítjük.";
    /// <summary>A védelem által elfogadott EXISTS-t SELECT 1-re egyszerűsíti, és elhagyja a fölösleges kiegészítéseket.</summary>
    protected override bool Rewrite(ParseResult parsed)
    {
        bool changed = false;
        foreach (var link in parsed.Descendants<SubLink>().Where(l => l.SubLinkType == SubLinkType.ExistsSublink))
        {
            if (link.Subselect?.SelectStmt is not { } query || !CanSimplify(query)) continue;
            bool simple = query.TargetList.Count == 1 && RewriteAst.Integer(query.TargetList[0].ResTarget.Val, out int one) && one == 1;
            if (simple && query.DistinctClause.Count == 0 && query.SortClause.Count == 0 && query.LimitCount is null) continue;
            query.TargetList.Clear();
            query.TargetList.Add(PgAst.Target(PgAst.Const(1)).AsNode());
            query.DistinctClause.Clear(); query.SortClause.Clear(); query.LimitCount = null; query.LimitOption = LimitOption.Default;
            changed = true;
        }
        return changed;
    }

    /// <summary>Kizárja azokat az elemeket, amelyek egyetlen sor létét vagy a kiértékelés mellékhatását megváltoztathatnák.</summary>
    private static bool CanSimplify(SelectStmt query)
    {
        if (query.Op != SetOperation.SetopNone || query.WithClause is not null || query.FromClause.Count == 0 ||
            RewriteAst.DirectRelations(query) is null || query.GroupClause.Count != 0 || query.HavingClause is not null ||
            query.WindowClause.Count != 0 || query.LimitOffset is not null)
            return false;
        if (query.DistinctClause.Any(node => node.NodeCase != Node.NodeOneofCase.None) ||
            query.LimitCount is not null && (!RewriteAst.Integer(query.LimitCount, out int limit) || limit <= 0))
            return false;
        if (query.SortClause.Any(node => node.SortBy is not { UseOp.Count: 0 } sort || !RewriteAst.IsColumnReference(sort.Node)))
            return false;
        if (!query.TargetList.All(target => IsSimpleTarget(target.ResTarget?.Val)))
            return false;
        return !RewriteAst.Contains(query, node => node is FuncCall or SubLink ||
            node is TypeCast cast && !RewriteAst.ParameterTypeCast(cast));
    }

    private static bool IsSimpleTarget(Node? value) => value is not null &&
        (RewriteAst.IsColumnReference(value) || value.ColumnRef?.Fields.LastOrDefault()?.AStar is not null || value.AConst is not null);
}
