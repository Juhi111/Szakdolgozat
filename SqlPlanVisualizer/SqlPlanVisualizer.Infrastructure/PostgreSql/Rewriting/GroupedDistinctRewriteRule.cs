using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Teljes csoportkulcsot megjelenítő GROUP BY mellett hagyja el a DISTINCT-et.</summary>
public sealed class GroupedDistinctRewriteRule : StructuralRewriteRule
{
    public const string Id = "GROUPED_DISTINCT_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "A csoportosítás már biztosítja az egyediséget";
    protected override string Explanation => "Minden csoportosító oszlop szerepel a kimenetben, így a csoportok már különböző eredménysorokat adnak. A DISTINCT elhagyható.";
    /// <summary>Az összes érintett SELECT-ben csak a már igazoltan egyedi csoportkimenet DISTINCT-jét törli.</summary>
    protected override bool Rewrite(ParseResult parsed)
    {
        bool changed = false;
        foreach (var query in RewriteAst.QueryScopes(parsed))
        {
            if (!CanRemoveDistinct(query)) continue;
            query.DistinctClause.Clear();
            changed = true;
        }
        return changed;
    }

    /// <summary>Minden csoportkulcsnak közvetlenül látszania kell a kimenetben; ismeretlen vagy sorokat sokszorozó kifejezés kizárt.</summary>
    private static bool CanRemoveDistinct(SelectStmt query)
    {
        if (query.DistinctClause.Count != 1 || query.DistinctClause[0].NodeCase != Node.NodeOneofCase.None || query.GroupClause.Count == 0)
            return false;
        if (!query.GroupClause.All(group => RewriteAst.IsColumnReference(group) &&
            query.TargetList.Any(target => RewriteAst.SameColumn(group, target.ResTarget?.Val))))
            return false;
        if (!query.TargetList.All(target => target.ResTarget?.Val is { } value &&
            (RewriteAst.IsColumnReference(value) || value.FuncCall is { Over: null } function && IsSupportedAggregate(function))))
            return false;
        return !RewriteAst.Contains(query, node => node is SubLink or RangeFunction ||
            node is FuncCall function && (function.Over is not null || !IsSupportedAggregate(function)));
    }

    private static bool IsSupportedAggregate(FuncCall function) =>
        RewriteAst.GetFunctionName(function) is "count" or "sum" or "avg" or "min" or "max" or "bool_and" or "bool_or";
}
