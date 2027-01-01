using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A LIKE/ILIKE minták wildcard- és kezdőwildcard-tulajdonságait rögzíti.</summary>
    public class LikeCollector : CollectorBase<A_Expr>
    {
        private readonly AstContextResolver contextResolver = new();

        /// <summary>A közös LIKE-mintaolvasó eredményéből gyűjt adatot; nem írja át a feltételt.</summary>
        protected override void CollectNode(A_Expr expression, NodeVisit context, SqlStatementSummary summary)
        {
            if (expression.Kind != A_Expr_Kind.AexprLike && expression.Kind != A_Expr_Kind.AexprIlike)
                return;

            if (expression.Name.Count != 1)
                return;

            string? operatorName = expression.Name[0].String?.Sval;

            if (operatorName != "~~" && operatorName != "~~*")
                return;

            AstClause clause = contextResolver.GetClause(context);

            if (clause != AstClause.Where && clause != AstClause.JoinOn)
                return;

            var pattern = LikePattern.Read(expression.Rexpr);
            if (pattern is null) return;

            summary.LikeOccurrences.Add(new LikeOccurrence
            {
                Pattern = pattern.Pattern,
                IsCaseInsensitive = operatorName == "~~*",
                HasWildcard = pattern.HasWildcard,
                HasLeadingWildcard = pattern.HasLeadingWildcard,
                SourceOffset = expression.Location >= 0 ? expression.Location : null
            });
        }
    }
}
