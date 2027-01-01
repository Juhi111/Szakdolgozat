using SqlPlanVisualizer.Core.Models.Occurrences;
using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A közvetlen oszlopot NOT IN allekérdezéssel szűrő előfordulásokat gyűjti.</summary>
    public class NotInSubqueryCollector : CollectorBase<BoolExpr>
    {
        private readonly AstContextResolver contextResolver = new();

        /// <summary>A parser NOT + ANY alakját olvassa vissza NOT IN-ként; csak WHERE/ON oszlopszűrést gyűjt.</summary>
        protected override void CollectNode(
            BoolExpr expression,
            NodeVisit context,
            SqlStatementSummary summary)
        {
            if (expression.Boolop != BoolExprType.NotExpr || expression.Args.Count != 1)
                return;

            var subLink = expression.Args[0].SubLink;

            if (subLink is null || subLink.SubLinkType != SubLinkType.AnySublink)
                return;

            if (subLink.OperName.Count != 0)
                return;

            if (subLink.Subselect?.SelectStmt is null)
                return;

            AstClause clause = contextResolver.GetClause(context);

            if (clause != AstClause.Where && clause != AstClause.JoinOn)
                return;

            var column = subLink.Testexpr?.ColumnRef;

            if (column is null)
                return;

            if (!AstColumnReferenceReader.TryRead(column, out string columnName, out string? qualifier))
                return;

            int? sourceOffset = expression.Location >= 0 ? expression.Location : subLink.Location >= 0 ? subLink.Location : null;

            summary.NotInSubqueryOccurrences.Add(
                new NotInSubqueryOccurrence
                {
                    ColumnName = columnName,
                    Qualifier = qualifier,
                    SourceOffset = sourceOffset
                }
            );
        }
    }
}
