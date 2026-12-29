using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    public class RandomOrderingCollector : CollectorBase<SelectStmt>
    {
        protected override void CollectNode(SelectStmt select, NodeVisit context, SqlStatementSummary summary)
        {
            foreach (var sortItem in select.SortClause)
            {
                var function = sortItem.SortBy?.Node?.FuncCall;

                if (function is null || !SqlFunctionPattern.IsRandom(function))
                    continue;

                summary.RandomOrderings.Add(new RandomOrderingOccurrence
                {
                    SourceOffset = function.Location >= 0 ? function.Location : null
                });
            }
        }
    }
}
