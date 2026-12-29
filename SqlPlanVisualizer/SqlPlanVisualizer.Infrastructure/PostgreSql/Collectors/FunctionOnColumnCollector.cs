using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

public class FunctionOnColumnCollector : CollectorBase<FuncCall>
{
    private readonly AstPathFormatter pathFormatter = new();
    private readonly AstContextResolver contextResolver = new();

    protected override void CollectNode(FuncCall function, NodeVisit context, SqlStatementSummary summary)
    {
        if (contextResolver.GetClause(context) is not (AstClause.Where or AstClause.JoinOn)) return;
        string name = RewriteAst.Name(function);
        if (name is not ("lower" or "upper") || function.Args.Count != 1) return;
        var column = function.Args[0].ColumnRef;
        if (column is null || !AstColumnReferenceReader.TryRead(column, out string columnName, out string? qualifier)) return;

        summary.FunctionOnColumnOccurrences.Add(new FunctionOnColumnOccurrence
        {
            FunctionName = name,
            ColumnName = columnName,
            Qualifier = qualifier,
            Location = pathFormatter.Format(context),
            SourceOffset = function.Location >= 0 ? function.Location : null
        });
    }
}
