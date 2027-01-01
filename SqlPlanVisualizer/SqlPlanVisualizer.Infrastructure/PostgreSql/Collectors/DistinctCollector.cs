using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>Külön rögzíti a DISTINCT/DISTINCT ON használatát és a kapcsolás jelenlétét.</summary>
    public class DistinctCollector : CollectorBase<SelectStmt>
    {
        /// <summary>A DISTINCT első kimeneti elemének pozícióját kapcsolja a megfigyeléshez.</summary>
        protected override void CollectNode(SelectStmt selectStatement, NodeVisit context, SqlStatementSummary summary)
        {
            if (selectStatement.DistinctClause.Count == 0)
                return;

            var firstTarget = selectStatement.TargetList
                .FirstOrDefault()?.ResTarget;

            int? sourceOffset =
                firstTarget != null && firstTarget.Location >= 0
                    ? firstTarget.Location
                    : null;

            summary.DistinctOccurrences.Add(new DistinctOccurrence
            {
                IsDistinctOn = selectStatement.DistinctClause[0].NodeCase != Node.NodeOneofCase.None,
                HasJoin = selectStatement.FromClause.Any(fromItem => fromItem.JoinExpr != null),
                SourceOffset = sourceOffset
            });
        }
    }
}
