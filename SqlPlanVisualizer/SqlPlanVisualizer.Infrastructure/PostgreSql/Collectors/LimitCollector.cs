using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A legkülső SELECT pozitív konstans sorkorlátját és rendezésének jelenlétét gyűjti.</summary>
    public class LimitCollector : CollectorBase<SelectStmt>
    {
        /// <summary>A belső SELECT-ek helyett a teljes eredményre vonatkozó sorkorlátot vizsgálja.</summary>
        protected override void CollectNode(SelectStmt selectStatement, NodeVisit context, SqlStatementSummary summary)
        {
            if (context.FindAncestor<SelectStmt>() is not null || context.Parent is not null)
                return;

            var limitConstant = selectStatement.LimitCount?.AConst;

            if (limitConstant is null || limitConstant.Isnull || limitConstant.Ival is null)
                return;

            long rowLimit = limitConstant.Ival.Ival;

            if (rowLimit <= 0)
                return;

            summary.LimitOccurrences.Add(new LimitOccurrence
            {
                RowLimit = rowLimit,
                HasOrderBy = selectStatement.SortClause.Count > 0,
                SourceOffset = limitConstant.Location >= 0 ? limitConstant.Location : null
            });
        }
    }
}
