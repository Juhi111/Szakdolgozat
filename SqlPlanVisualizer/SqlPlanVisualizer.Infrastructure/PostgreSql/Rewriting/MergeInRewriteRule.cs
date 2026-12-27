using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class MergeInRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    public const string Id = "MERGE_IN_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "IN-listák közös értékeinek megtartása";
    protected override string Explanation => "Az AND-dal összekötött IN-listákból csak a mindegyikben szereplő értékeket hagyjuk meg. Üres metszetnél egyetlen sor sem teljesíti a WHERE feltételt.";
    protected override bool Supports(SelectStmt s) => RewriteAst.Supported(s);
    protected override bool Rewrite(SelectStmt s)
    {
        var relation = s.FromClause[0].RangeVar;
        if (Table(relation) is not { } table) return false;
        var conditions = RewriteAst.Conjuncts(s.WhereClause);
        var lists = conditions.Where(n => n.AExpr is { Kind: A_Expr_Kind.AexprIn, Name.Count: 1 } e &&
            e.Name[0].String?.Sval == "=" && NumericColumn(Column(e.Lexpr, relation, table)) &&
            e.Rexpr?.List is { Items.Count: > 0 } list && list.Items.All(v => RewriteAst.Integer(v, out _)))
            .GroupBy(n => Column(n.AExpr.Lexpr, relation, table)!.Name).FirstOrDefault(g => g.Count() > 1)?.ToArray();
        if (lists is null) return false;
        var common = lists[0].AExpr.Rexpr.List.Items.Select(n => n.AConst.Ival.Ival).ToHashSet();
        foreach (var list in lists.Skip(1)) common.IntersectWith(list.AExpr.Rexpr.List.Items.Select(n => n.AConst.Ival.Ival));
        var replacement = lists[0].Clone();
        replacement.AExpr.Rexpr.List.Items.Clear();
        replacement.AExpr.Rexpr.List.Items.Add(common.Order().Select(v => PgAst.Const(v).AsNode()));
        if (common.Count == 0) replacement = PgAst.Const(false).AsNode();
        var remaining = conditions.Where(n => !lists.Contains(n)).Select(n => n.Clone()).Append(replacement).ToArray();
        s.WhereClause = remaining.Length == 1 ? remaining[0] : PgAst.And(remaining).AsNode();
        return true;
    }
}
