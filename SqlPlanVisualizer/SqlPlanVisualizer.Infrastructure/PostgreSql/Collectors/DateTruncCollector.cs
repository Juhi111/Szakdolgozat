using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

/// <summary>Az oszlopot időegységre csonkoló szűréseket gyűjti az elemzési szabályhoz.</summary>
public sealed class DateTruncCollector : CollectorBase<FuncCall>
{
    /// <summary>Az időegységet és az eredeti oszlophivatkozást tárolja; önmagában még nem igazol oszloptípust.</summary>
    protected override void CollectNode(FuncCall function, NodeVisit context, SqlStatementSummary summary)
    {
        if (new AstContextResolver().GetClause(context) is not (AstClause.Where or AstClause.JoinOn) ||
            RewriteAst.GetFunctionName(function) != "date_trunc" || function.Args.Count is < 2 or > 3 ||
            !RewriteAst.Text(function.Args[0], out var part) || !RewriteAst.IsColumnReference(function.Args[1]))
            return;
        summary.DateTruncOccurrences.Add(new(part, function.Args[1].Deparse().GetValueOrThrow(), function.Location >= 0 ? function.Location : null));
    }
}
