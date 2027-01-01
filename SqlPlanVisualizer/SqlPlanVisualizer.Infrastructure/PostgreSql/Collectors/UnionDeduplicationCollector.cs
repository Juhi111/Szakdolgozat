using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A duplikációszűrést végző UNION előfordulásait rögzíti.</summary>
    public class UnionDeduplicationCollector : CollectorBase<SelectStmt>
    {
        /// <summary>UNION ALL helyett csak a duplikációszűrést végző UNION-t jelöli.</summary>
        protected override void CollectNode(SelectStmt select, NodeVisit context, SqlStatementSummary summary)
        {
            if (select.Op != SetOperation.SetopUnion || select.All)
                return;

            summary.UnionDeduplications.Add(new UnionDeduplicationOccurrence
            {
                SourceOffset = FindLeftTargetOffset(select)
            });
        }

        /// <summary>A halmazművelet bal szélső SELECT-jének első ismert kimeneti pozícióját használja.</summary>
        private static int? FindLeftTargetOffset(SelectStmt select)
        {
            var current = select;

            while (current.Larg != null)
                current = current.Larg;

            foreach (var target in current.TargetList)
            {
                var result = target.ResTarget;

                if (result != null && result.Location >= 0)
                    return result.Location;
            }

            return null;
        }
    }
}
