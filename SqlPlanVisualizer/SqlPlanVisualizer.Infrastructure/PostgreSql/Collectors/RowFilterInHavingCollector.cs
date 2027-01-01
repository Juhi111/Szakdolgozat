using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using System.Linq;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors
{
    /// <summary>A közvetlen csoportkulcs HAVING-beli konstans összehasonlításait gyűjti.</summary>
    public class RowFilterInHavingCollector : CollectorBase<A_Expr>
    {
        /// <summary>Csak közvetlen GROUP BY oszlop és egész konstans önálló vagy AND alatti összehasonlítását jelöli.</summary>
        protected override void CollectNode(A_Expr expression, NodeVisit context, SqlStatementSummary summary)
        {
            if (expression.Kind != A_Expr_Kind.AexprOp || expression.Name.Count != 1)
                return;

            string? operatorName = expression.Name[0].String?.Sval;

            if (operatorName is not ("=" or "<>" or "!=" or "<" or "<=" or ">" or ">="))
                return;

            var select = FindHavingSelect(context);

            if (select is null || select.Op != SetOperation.SetopNone || select.GroupClause.Count == 0)
                return;

            if (select.GroupClause.Any(item => item.ColumnRef is null))
                return;

            ColumnRef column;
            int constantValue;
            bool isColumnOnLeft;

            if (expression.Lexpr?.ColumnRef is ColumnRef leftColumn &&
                RewriteAst.Integer(expression.Rexpr, out constantValue))
            {
                column = leftColumn;
                isColumnOnLeft = true;
            }
            else if (expression.Rexpr?.ColumnRef is ColumnRef rightColumn &&
                     RewriteAst.Integer(expression.Lexpr, out constantValue))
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

            if (!select.GroupClause.Any(item => RewriteAst.SameColumn(column.AsNode(), item)))
                return;

            summary.RowFiltersInHaving.Add(new RowFilterInHavingOccurrence
            {
                ColumnName = columnName,
                Qualifier = qualifier,
                Operator = operatorName,
                ConstantValue = constantValue,
                IsColumnOnLeft = isColumnOnLeft,
                SourceOffset = expression.Location >= 0 ? expression.Location : null
            });
        }

        /// <summary>Csak megszakítás nélküli AND-láncon keres HAVING tulajdonost; OR vagy más kifejezés alatt nem mozgatható a feltétel.</summary>
        private static SelectStmt? FindHavingSelect(NodeVisit context)
        {
            if (new AstContextResolver().GetClause(context) != SqlPlanVisualizer.Core.Enums.AstClause.Having) return null;
            foreach (var parent in context.Ancestors)
            {
                if (parent is SelectStmt select) return select;
                if (parent is not BoolExpr { Boolop: BoolExprType.AndExpr }) return null;
            }
            return null;
        }
    }
}
