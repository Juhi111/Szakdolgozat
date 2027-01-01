using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Igazolt numerikus oszlop IN-listáit metszi vagy egyesíti az AND/OR kapcsolat szerint.</summary>
public sealed class MergeInRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    public const string Id = "MERGE_IN_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "IN-listák összevonása";
    protected override string Explanation => "AND esetén a közös, OR esetén az összes felsorolt értéket tartjuk meg egyetlen IN-listában. Az üres AND-metszet egyetlen sort sem enged át a WHERE feltételen.";
    protected override bool Supports(SelectStmt s) => RewriteAst.IsSimpleSingleTableSelect(s);
    /// <summary>A WHERE megfelelő ágán belül von össze listákat; üres AND-metszet esetén FALSE szűrést készít.</summary>
    protected override bool Rewrite(SelectStmt s)
    {
        var relation = s.FromClause[0].RangeVar;
        if (Table(relation) is not { } table) return false;
        var conditions = RewriteAst.Conjuncts(s.WhereClause);
        // A WHERE önálló OR-ja és az AND-tagként szereplő OR-listák is helyben maradnak.
        for (int i = 0; i < conditions.Count; i++)
            if (conditions[i].BoolExpr is { Boolop: BoolExprType.OrExpr } either && Merge(either.Args.ToList(), false) is { } union)
            {
                conditions[i] = union;
                s.WhereClause = conditions.Count == 1 ? union : PgAst.And(conditions.ToArray()).AsNode();
                return true;
            }
        if (Merge(conditions, true) is not { } intersection) return false;
        s.WhereClause = intersection;
        return true;

        // Egy oszlop egy listacsoportját vonjuk össze; a többi feltétel ugyanabban az AND/OR kapcsolatban marad.
        Node? Merge(List<Node> terms, bool intersect)
        {
            var lists = terms.Where(n => n.AExpr is { Kind: A_Expr_Kind.AexprIn, Name.Count: 1 } e &&
                e.Name[0].String?.Sval == "=" && NumericColumn(Column(e.Lexpr, relation, table)) &&
                e.Rexpr?.List is { Items.Count: > 0 } list && list.Items.All(v => RewriteAst.Integer(v, out _)))
                .GroupBy(n => Column(n.AExpr.Lexpr, relation, table)!.Name).FirstOrDefault(g => g.Count() > 1)?.ToArray();
            if (lists is null) return null;
            var common = lists[0].AExpr.Rexpr.List.Items.Select(n => n.AConst.Ival.Ival).ToHashSet();
            foreach (var list in lists.Skip(1))
            {
                var values = list.AExpr.Rexpr.List.Items.Select(n => n.AConst.Ival.Ival);
                if (intersect) common.IntersectWith(values); else common.UnionWith(values);
            }
            var replacement = lists[0].Clone();
            replacement.AExpr.Rexpr.List.Items.Clear();
            replacement.AExpr.Rexpr.List.Items.Add(common.Order().Select(v => PgAst.Const(v).AsNode()));
            if (common.Count == 0) replacement = PgAst.Const(false).AsNode();
            var remaining = terms.Where(n => !lists.Contains(n)).Select(n => n.Clone()).Append(replacement).ToArray();
            return remaining.Length == 1 ? remaining[0] : (intersect ? PgAst.And(remaining) : PgAst.Or(remaining)).AsNode();
        }
    }
}
