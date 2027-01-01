using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Az egyedi bal oldali kimenethez szükséges találatot JOIN helyett EXISTS-szel ellenőrzi.</summary>
public sealed class DistinctJoinExistsRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    protected override string RuleId => "DISTINCT_JOIN_EXISTS_REWRITE";
    protected override string Title => "Összekapcsolás helyett a találat létezését vizsgáljuk";
    protected override string Explanation => "Csak a bal tábla adataira van szükség, teljes elsődleges kulccsal. Az EXISTS elkerüli a jobb oldali találatok miatti ismétlődést, ezért a DISTINCT is elhagyható.";
    /// <summary>Igazolja a bal kimenet egyediségét, megtartja annak szűrését, majd elhagyja a többszöröző JOIN-t.</summary>
    protected override bool Rewrite(SelectStmt s)
    {
        if (!PlainDistinct(s) || !Join(s, JoinType.JoinInner, out var join, out var left, out var right, out var lt, out _) || !UniqueProjection(s, left, lt) || !OnlyLeft(s.WhereClause, left, lt))
            return false;
        var filter = s.WhereClause?.Clone();
        var exists = ReplaceJoin(s, left, right, join.Quals, false);
        if (filter is not null)
            s.WhereClause = PgAst.And(filter, exists).AsNode();
        s.DistinctClause.Clear();
        return true;
    }
}
