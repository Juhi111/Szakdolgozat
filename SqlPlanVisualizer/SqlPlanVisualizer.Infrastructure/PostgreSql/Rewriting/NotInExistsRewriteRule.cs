using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public sealed class NotInExistsRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    protected override string RuleId => "NOT_IN_EXISTS_REWRITE";
    protected override string Title => "Hiányzó kapcsolat keresése NOT EXISTS segítségével";
    protected override string Explanation => "A változat azt vizsgálja, hiányzik-e a kapcsolódó sor. Mindkét összehasonlított oszlop tiltja a NULL értéket, így az egyszerű NOT IN feltétel átalakítható.";
    protected override bool Supports(SelectStmt s)
    {
        var shape = s.Clone();
        shape.SortClause.Clear();
        shape.LimitCount = null;
        shape.LimitOffset = null;
        return Simple(shape);
    }
    protected override bool Rewrite(SelectStmt s)
    {
        if (s.FromClause[0].RangeVar is not { } outer || Table(outer) is not { } ot || !Projection(s, outer, ot))
            return false;
        foreach (var slot in RewriteAst.Predicates(s))
        {
            if (slot.BoolExpr is not { Boolop: BoolExprType.NotExpr } not || not.Args.Count != 1 ||
                not.Args[0].SubLink is not { SubLinkType: SubLinkType.AnySublink } link || link.OperName.Count != 0 ||
                link.Subselect?.SelectStmt is not { } inner || !Simple(inner) || inner.WithClause is not null ||
                inner.DistinctClause.Count != 0 || inner.TargetList.Count != 1 ||
                inner.FromClause[0].RangeVar is not { } relation || Table(relation) is not { } it ||
                Qualifier(outer) == Qualifier(relation) || !OnlyInnerFilter(inner.WhereClause))
                continue;
            var left = Column(link.Testexpr, outer, ot);
            var right = Column(inner.TargetList[0].ResTarget?.Val, relation, it);
            if (!SameEqualityType(left, right) || left!.IsNullable != false || right!.IsNullable != false)
                continue;
            var predicate = PgAst.Op("=", (QualifiedColumn(relation, right.Name)).Clone(), (QualifiedColumn(outer, left.Name)).Clone()).AsNode();
            if (inner.WhereClause is not null)
                predicate = PgAst.And(inner.WhereClause.Clone(), predicate).AsNode();
            var replacement = Exists(relation, predicate, true);
            s.Rewrite(visit => ReferenceEquals(visit.Node, slot.Unwrap()) ? NodeEdit.ReplaceWith(replacement) : NodeEdit.Keep);
            return true;
        }
        return false;
    }
    private static bool OnlyInnerFilter(Node? node) => node is null || !RewriteAst.Contains(node, n => n is FuncCall or SubLink or TypeCast);
}
