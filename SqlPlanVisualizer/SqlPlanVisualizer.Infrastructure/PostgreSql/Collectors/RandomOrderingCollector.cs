using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>Az ORDER BY random() előfordulásait gyűjti a véletlen rendezés magyarázatához.</summary>
    public class RandomOrderingCollector : CollectorBase<SelectStmt>
    {
        /// <summary>A rendezési listából a beépített random() hívások helyét tárolja.</summary>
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
