using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

/// <summary>Az OR-egyenlőségek, egyelemű és ismétlődő IN-listák egyszerűsíthető alakjait jelöli.</summary>
public sealed class PredicateSimplificationCollector : CollectorBase<Google.Protobuf.IMessage>
{
    private readonly AstContextResolver _resolver = new();
    /// <summary>A közös mintafelismerők eredményét egyszerűsítéstípussal és forráspozícióval rögzíti.</summary>
    protected override void CollectNode(Google.Protobuf.IMessage message, NodeVisit context, SqlStatementSummary summary)
    {
        if (_resolver.GetClause(context) is not (AstClause.Where or AstClause.JoinOn))
            return;
        if (message is not (A_Expr or BoolExpr)) return;
        var node = message.AsNode();
        PredicateSimplificationKind? kind = null;
        if (ListPredicatePattern.OrEquals(node, out _, out _))
            kind = PredicateSimplificationKind.OrEqualityChain;
        else if (ListPredicatePattern.InList(node, out _, out var values))
        {
            if (values.Count == 1)
                kind = PredicateSimplificationKind.SingletonIn;
            else if (values.DistinctBy(RewriteAst.LiteralKey).Count() < values.Count)
                kind = PredicateSimplificationKind.DuplicateInValues;
        }
        if (kind is null)
            return;
        summary.PredicateSimplifications.Add(new PredicateSimplificationOccurrence
        {
            Kind = kind.Value,
            SourceOffset = ListPredicatePattern.Offset(node)
        });
    }
}
