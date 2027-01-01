using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A jobb oldali találat hiányát LEFT JOIN helyett NOT EXISTS-szel fejezi ki.</summary>
public sealed class LeftJoinAntiRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    protected override string RuleId => "LEFT_JOIN_ANTI_REWRITE";
    protected override string Title => "Hiányzó kapcsolatok közvetlen vizsgálata";
    protected override string Explanation => "A LEFT JOIN és az üres jobb oldal keresése helyett NOT EXISTS ellenőrzi, hogy nincs kapcsolódó sor. A kimenetben csak a bal tábla oszlopai szerepelnek.";
    /// <summary>A jobb tábla nem NULL oszlopán kért IS NULL jelöli a hiányzó találatot; a bal szűrések megmaradnak.</summary>
    protected override bool Rewrite(SelectStmt s)
    {
        if (s.DistinctClause.Count != 0 || !Join(s, JoinType.JoinLeft, out var join, out var left, out var right, out var lt, out var rt))
            return false;
        var conditions = RewriteAst.Conjuncts(s.WhereClause);
        int index = conditions.FindIndex(slot => slot.NullTest is { Nulltesttype: NullTestType.IsNull, Argisrow: false } test &&
            Column(test.Arg, right, rt, false)?.IsNullable == false);
        if (index < 0 || conditions.Where((_, i) => i != index).Any(slot => !OnlyLeft(slot, left, lt)))
            return false;
        var remaining = conditions.Where((_, i) => i != index).Select(slot => slot.Clone()).ToList();
        var notExists = ReplaceJoin(s, left, right, join.Quals, true);
        if (remaining.Count > 0)
            s.WhereClause = PgAst.And(remaining.Append(notExists).ToArray()).AsNode();
        return true;
    }
}
