using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>
    /// Összegyűjti a felső szintű lekérdezés szerkezeti jellemzőit.
    /// </summary>
    public class QueryBlockCollector : CollectorBase<SelectStmt>
    {
        /// <summary>A legkülső SELECT szerkezetét írja a TopLevelQuery modellbe; a belső lekérdezések nem írják felül.</summary>
        protected override void CollectNode(SelectStmt select, NodeVisit context, SqlStatementSummary summary)
        {
            if (context.FindAncestor<SelectStmt>() is not null) return;

            var query = new SqlQueryBlockSummary
            {
                IsSetOperation = select.Op != SetOperation.SetopNone,
                IsUnionDistinct = select.Op == SetOperation.SetopUnion && !select.All,
                HasGroupBy = select.GroupClause.Count > 0,
                OffsetSourceOffset = select.LimitOffset?.AConst is { Location: >= 0 } offset ? offset.Location : null,
                HasDistinct = select.DistinctClause.Count > 0,
                OrdersByRandom = select.SortClause.Any(item => SqlFunctionPattern.IsRandom(item.SortBy?.Node?.FuncCall)),
                HasOrderBy = select.SortClause.Count > 0,
                HasRowLimit = select.LimitCount is not null && select.LimitCount.AConst?.Isnull != true,
                HasOnlyDirectRelations = HasOnlyDirectRelations(select)
            };

            foreach (var item in select.FromClause)
            {
                var relation = item.RangeVar;

                if (relation is null)
                    continue;

                query.Relations.Add(new SqlRelationSummary
                {
                    RelationName = relation.Relname,
                    SchemaName = string.IsNullOrEmpty(relation.Schemaname) ? null : relation.Schemaname,
                    Alias = relation.Alias?.Aliasname
                });
            }

            summary.TopLevelQuery = query;
        }

        /// <summary>Ellenőrzi, hogy a FROM csak közvetlen táblahivatkozásokat tartalmaz-e.</summary>
        private static bool HasOnlyDirectRelations(SelectStmt select)
        {
            if (select.FromClause.Count == 0 || select.WithClause is not null)
                return false;

            foreach (var item in select.FromClause)
            {
                if (item.RangeVar is null)
                    return false;
            }

            return true;
        }
    }
}
