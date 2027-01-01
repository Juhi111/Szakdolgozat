using System.Collections.Generic;
using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>Oszlopok és szövegkonstansok összefűzését ismeri fel a szűrőfeltételekben.</summary>
    public class ConcatenationCollector : CollectorBase<A_Expr>
    {
        private readonly AstContextResolver contextResolver = new();

        /// <summary>Csak a legkülső összefűzést rögzíti, hogy egy lánc ne eredményezzen több azonos figyelmeztetést.</summary>
        protected override void CollectNode(A_Expr expression, NodeVisit context, SqlStatementSummary summary)
        {
            if (!IsConcatenation(expression))
                return;

            AstClause clause = contextResolver.GetClause(context);

            if (clause != AstClause.Where && clause != AstClause.JoinOn)
                return;

            if (context.Parent is A_Expr parentExpression && IsConcatenation(parentExpression) && (ReferenceEquals(parentExpression.Lexpr?.AExpr, expression) || ReferenceEquals(parentExpression.Rexpr?.AExpr, expression)))
                return;

            if (!TryReadColumns(expression, out var columns))
                return;

            summary.ConcatenationOccurrences.Add(
                new ConcatenationOccurrence
                {
                    ColumnReferences = columns,
                    SourceOffset = expression.Location >= 0 ? expression.Location : null
                });
        }

        private static bool IsConcatenation(A_Expr expression)
        {
            return expression.Kind == A_Expr_Kind.AexprOp && expression.Name.Count == 1 && expression.Name[0].String?.Sval == "||";
        }

        /// <summary>A láncot veremmel járja be; csak oszlopot és nem NULL szövegliterált enged, más kifejezésnél megáll.</summary>
        private static bool TryReadColumns(A_Expr expression, out List<string> columns)
        {
            columns = new List<string>();

            if (expression.Lexpr is null || expression.Rexpr is null)
                return false;

            var pending = new Stack<Node>();

            pending.Push(expression.Rexpr);
            pending.Push(expression.Lexpr);

            while (pending.Count > 0)
            {
                var node = pending.Pop();

                if (node.AExpr is A_Expr nested && IsConcatenation(nested))
                {
                    if (nested.Lexpr is null || nested.Rexpr is null)
                        return false;

                    pending.Push(nested.Rexpr);
                    pending.Push(nested.Lexpr);
                    continue;
                }

                if (node.ColumnRef is ColumnRef column)
                {
                    if (!AstColumnReferenceReader.TryRead(column, out string columnName, out string? qualifier))
                    {
                        return false;
                    }

                    string reference = string.IsNullOrEmpty(qualifier) ? columnName : $"{qualifier}.{columnName}";

                    columns.Add(reference);
                    continue;
                }

                var constant = node.AConst;

                if (constant != null && !constant.Isnull && constant.Sval != null)
                    continue;

                return false;
            }

            return columns.Count > 0;
        }
    }
}
