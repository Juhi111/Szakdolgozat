using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A pozitív konstans OFFSET értékét gyűjti a lapozási megfigyeléshez.</summary>
    public class OffsetCollector : CollectorBase<SelectStmt>
    {
        /// <summary>Csak ismert, pozitív egész eltolásból készít méretadatot; paraméter értékét nem becsüli meg.</summary>
        protected override void CollectNode(SelectStmt select, NodeVisit context, SqlStatementSummary summary)
        {
            var constant = select.LimitOffset?.AConst;

            if (constant is null || constant.Isnull || constant.Ival is null)
                return;

            long rowOffset = constant.Ival.Ival;

            if (rowOffset <= 0)
                return;

            summary.OffsetOccurrences.Add(new OffsetOccurrence
            {
                RowOffset = rowOffset,
                SourceOffset = constant.Location >= 0 ? constant.Location : null
            });
        }
    }
}
