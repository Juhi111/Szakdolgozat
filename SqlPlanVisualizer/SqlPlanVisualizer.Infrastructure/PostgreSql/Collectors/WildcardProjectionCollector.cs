using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A kimeneti csillagokat gyűjti, a közvetlen egyszerű EXISTS jelentéktelen kimenetét kihagyva.</summary>
    public class WildcardProjectionCollector : CollectorBase<SelectStmt>
    {
        /// <summary>A csillaghoz megtartja a táblaminősítést, így a későbbi magyarázat megnevezheti a kimenetet.</summary>
        protected override void CollectNode(SelectStmt selectStatement, NodeVisit context, SqlStatementSummary summary)
        {
            if (IsDirectSimpleExistsQuery(selectStatement, context))
                return;

            foreach (var target in selectStatement.TargetList)
            {
                var columnRef = target.ResTarget?.Val?.ColumnRef;

                if (columnRef is null)
                    continue;

                var qualifierParts = new List<string>();

                foreach (var field in columnRef.Fields)
                {
                    if (field.String != null)
                        qualifierParts.Add(field.String.Sval);

                    if (field.AStar is null)
                        continue;

                    summary.WildcardProjections.Add(new WildcardProjectionOccurrence
                    {
                        Qualifier = qualifierParts.Count > 0 ? string.Join(".", qualifierParts) : null,
                        SourceOffset = columnRef.Location >= 0 ? columnRef.Location : null
                    });

                    break;
                }
            }
        }

        /// <summary>Egyszerű EXISTS-ben a kimeneti csillag nem jelent fölösleges oszlopbetöltési igényt.</summary>
        private static bool IsDirectSimpleExistsQuery(SelectStmt selectStatement, NodeVisit context)
        {
            return selectStatement.Op == SetOperation.SetopNone
                && context.Parent is SubLink subLink
                && subLink.SubLinkType == SubLinkType.ExistsSublink
                && ReferenceEquals(subLink.Subselect?.SelectStmt, selectStatement);
        }
    }
}
