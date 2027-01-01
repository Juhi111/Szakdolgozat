using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Metaadatokkal igazolt NULL-mentes NOT IN allekérdezéshez készít NOT EXISTS változatot.</summary>
public sealed class NotInExistsRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    protected override string RuleId => "NOT_IN_EXISTS_REWRITE";
    protected override string Title => "Hiányzó kapcsolat keresése NOT EXISTS segítségével";
    protected override string Explanation => "A változat azt vizsgálja, hiányzik-e a kapcsolódó sor. Mindkét összehasonlított oszlop tiltja a NULL értéket, így az egyszerű NOT IN feltétel átalakítható.";
    /// <summary>A külső rendezés és lapozás megmaradhat, mert csak a szűrés alatti allekérdezést cseréljük.</summary>
    protected override bool Supports(SelectStmt s)
    {
        var shape = s.Clone();
        shape.SortClause.Clear();
        shape.LimitCount = null;
        shape.LimitOffset = null;
        return Simple(shape);
    }
    /// <summary>Minden összevetett oszloppár típusát és NULL-mentességét igazolja a korrelált NOT EXISTS elkészítése előtt.</summary>
    protected override bool Rewrite(SelectStmt s)
    {
        if (s.FromClause[0].RangeVar is not { } outer || Table(outer) is not { } ot || !Projection(s, outer, ot))
            return false;
        foreach (var slot in RewriteAst.Predicates(s))
        {
            if (slot.BoolExpr is not { Boolop: BoolExprType.NotExpr } not || not.Args.Count != 1 ||
                not.Args[0].SubLink is not { SubLinkType: SubLinkType.AnySublink } link || link.OperName.Count != 0 ||
                link.Subselect?.SelectStmt is not { } inner || !Simple(inner) || inner.WithClause is not null ||
                inner.DistinctClause.Count != 0 || inner.TargetList.Count == 0 ||
                inner.FromClause[0].RangeVar is not { } relation || Table(relation) is not { } it ||
                Qualifier(outer) == Qualifier(relation) || !OnlyInnerFilter(inner.WhereClause))
                continue;
            var outerColumns = link.Testexpr?.RowExpr is { } row ? row.Args.ToArray() : [link.Testexpr];
            if (outerColumns.Length != inner.TargetList.Count) continue;
            var predicates = new List<Node>();
            for (int i = 0; i < outerColumns.Length; i++)
            {
                var left = Column(outerColumns[i], outer, ot);
                var right = Column(inner.TargetList[i].ResTarget?.Val, relation, it);
                if (!SameEqualityType(left, right) || left!.IsNullable != false || right!.IsNullable != false) break;
                predicates.Add(PgAst.Op("=", QualifiedColumn(relation, right.Name), QualifiedColumn(outer, left.Name)).AsNode());
            }
            if (predicates.Count != outerColumns.Length) continue;
            var predicate = predicates.Count == 1 ? predicates[0] : PgAst.And(predicates.ToArray()).AsNode();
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
