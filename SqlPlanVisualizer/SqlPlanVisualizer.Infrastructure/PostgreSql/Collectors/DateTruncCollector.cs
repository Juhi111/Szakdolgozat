using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

public sealed class DateTruncCollector : CollectorBase<FuncCall>
{
    protected override void CollectNode(FuncCall function, AstVisitContext context, SqlStatementSummary summary)
    {
        if (new AstContextResolver().GetClause(context) is not (AstClause.Where or AstClause.JoinOn) ||
            RewriteAst.Name(function) != "date_trunc" || function.Args.Count is < 2 or > 3 ||
            !RewriteAst.Text(function.Args[0], out var part) || !RewriteAst.Column(function.Args[1]))
            return;
        summary.DateTruncOccurrences.Add(new(part, RewriteAst.ColumnSql(function.Args[1]), function.Location >= 0 ? function.Location : null));
    }
}
