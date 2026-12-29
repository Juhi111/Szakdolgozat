using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class CoalesceFilterRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    public const string Id = "COALESCE_FILTER_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "Fölösleges NULL-helyettesítés elhagyása a szűrésből";
    protected override string Explanation => "A helyettesítő érték sem teljesíti a feltételt, ezért a NULL-os sor mindkét változatban kiesik. Közvetlenül az oszlopra szűrünk; a WHERE feltétel megmarad.";
    protected override bool Supports(SelectStmt s) => RewriteAst.IsSimpleSingleTableSelect(s);
    protected override bool Rewrite(SelectStmt s)
    {
        var relation = s.FromClause[0].RangeVar;
        if (Table(relation) is not { } table) return false;
        foreach (var node in RewriteAst.Conjuncts(s.WhereClause))
        {
            if (node.AExpr is not { } expression) continue;
            var value = expression.Lexpr; var constant = expression.Rexpr;
            string op = RewriteAst.Op(expression);
            bool reverse = value?.CoalesceExpr is null && constant?.CoalesceExpr is not null;
            if (reverse) { (value, constant) = (constant, value); op = RewriteAst.ReverseComparison(op); }
            if (value?.CoalesceExpr is not { Args.Count: 2 } coalesce || !NumericColumn(Column(coalesce.Args[0], relation, table)) ||
                !RewriteAst.Integer(coalesce.Args[1], out int fallback) || !RewriteAst.Integer(constant, out int limit)) continue;
            bool? matches = op switch
            {
                "=" => fallback == limit,
                "<>" => fallback != limit,
                ">" => fallback > limit,
                ">=" => fallback >= limit,
                "<" => fallback < limit,
                "<=" => fallback <= limit,
                _ => null
            };
            if (matches != false) continue;
            if (reverse) expression.Rexpr = coalesce.Args[0].Clone(); else expression.Lexpr = coalesce.Args[0].Clone();
            return true;
        }
        return false;
    }
}
