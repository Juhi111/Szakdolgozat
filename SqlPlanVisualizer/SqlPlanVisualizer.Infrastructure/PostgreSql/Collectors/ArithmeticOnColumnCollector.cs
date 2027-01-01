using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using SqlPlanVisualizer.Core.Models.Occurrences;
using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>WHERE és JOIN ON feltételek oszlopon végzett, konstansos aritmetikáját rögzíti.</summary>
    public class ArithmeticOnColumnCollector : CollectorBase<A_Expr>
    {
        private readonly AstContextResolver contextResolver = new();

        /// <summary>A felismerés megőrzi az operandusok sorrendjét és az operátor helyét a későbbi magyarázathoz.</summary>
        protected override void CollectNode(A_Expr expression, NodeVisit context, SqlStatementSummary summary)
        {
            if (expression.Kind != A_Expr_Kind.AexprOp)
                return;

            if (expression.Name.Count != 1)
                return;

            string? operatorName = expression.Name[0].String?.Sval;

            if (operatorName != "+" && operatorName != "-" && operatorName != "*" && operatorName != "/")
                return;

            AstClause clause = contextResolver.GetClause(context);

            if (clause != AstClause.Where && clause != AstClause.JoinOn)
                return;

            ColumnRef column;
            int constantValue;
            bool isColumnOnLeft;

            if (expression.Lexpr?.ColumnRef is ColumnRef leftColumn && RewriteAst.Integer(expression.Rexpr, out constantValue))
            {
                column = leftColumn;
                isColumnOnLeft = true;
            }
            else if (
                expression.Rexpr?.ColumnRef is ColumnRef rightColumn && RewriteAst.Integer(expression.Lexpr, out constantValue))
            {
                column = rightColumn;
                isColumnOnLeft = false;
            }
            else
            {
                return;
            }

            if (!AstColumnReferenceReader.TryRead(column, out string columnName, out string? qualifier))
                return;

            summary.ArithmeticOnColumnOccurrences.Add(
                new ArithmeticOnColumnOccurrence
                {
                    ColumnName = columnName,
                    Qualifier = qualifier,
                    Operator = operatorName,
                    ConstantValue = constantValue,
                    IsColumnOnLeft = isColumnOnLeft,
                    SourceOffset = expression.Location >= 0 ? expression.Location : null
                });
        }
    }
}
