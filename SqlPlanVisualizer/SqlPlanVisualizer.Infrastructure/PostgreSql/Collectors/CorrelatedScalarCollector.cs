using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

/// <summary>Csak közvetlen felső szintű skalár kimenet, egyértelmű, minősített külső hivatkozással.</summary>
public sealed class CorrelatedScalarCollector : CollectorBase<SelectStmt>
{
    protected override void CollectNode(SelectStmt select, AstVisitContext context, SqlStatementSummary summary)
    {
        for (var parent = context.Parent; parent is not null; parent = parent.Parent)
            if (parent.Node is SelectStmt)
                return;
        if (select.WithClause is not null || select.Op != SetOperation.SetopNone || RewriteAst.DirectRelations(select) is not { } outer)
            return;
        var outerNames = outer.Select(r => r.Alias?.Aliasname ?? r.Relname).ToArray();
        if (outerNames.Distinct().Count() != outerNames.Length)
            return;
        for (int index = 0; index < select.TargetList.Count; index++)
        {
            if (select.TargetList[index].ResTarget?.Val?.SubLink is not { SubLinkType: SubLinkType.ExprSublink } link ||
                link.Subselect?.SelectStmt is not { } inner || inner.WithClause is not null || inner.Op != SetOperation.SetopNone ||
                RewriteAst.DirectRelations(inner) is not { } local || RewriteAst.Contains(inner, n => n is SubLink or RangeSubselect))
                continue;
            var localNames = local.Select(r => r.Alias?.Aliasname ?? r.Relname).ToHashSet(StringComparer.Ordinal);
            bool correlated = RewriteAst.Contains(inner, n => n is ColumnRef { Fields.Count: 2 } col && col.Fields.All(f => f.String is not null) &&
                outerNames.Contains(col.Fields[0].String.Sval) && !localNames.Contains(col.Fields[0].String.Sval));
            if (correlated)
                summary.CorrelatedScalarOccurrences.Add(new(index, select.TargetList.Count, link.Location >= 0 ? link.Location : null));
        }
    }
}
