using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A NATURAL JOIN jelenlétét és a kapcsolás megközelítő forráspozícióját rögzíti.</summary>
    public class NaturalJoinCollector : CollectorBase<JoinExpr>
    {
        /// <summary>A jobb, ennek hiányában a bal táblahivatkozás pozícióját használja a NATURAL JOIN helyjelölésére.</summary>
        protected override void CollectNode(JoinExpr join, NodeVisit context, SqlStatementSummary summary)
        {
            if (!join.IsNatural)
                return;

            int? sourceOffset = GetRelationOffset(join.Rarg) ?? GetRelationOffset(join.Larg);

            summary.NaturalJoins.Add(new NaturalJoinOccurrence
            {
                SourceOffset = sourceOffset
            });
        }

        private static int? GetRelationOffset(Node? node)
        {
            var relation = node?.RangeVar;

            return relation != null && relation.Location >= 0
                ? relation.Location
                : null;
        }
    }
}
