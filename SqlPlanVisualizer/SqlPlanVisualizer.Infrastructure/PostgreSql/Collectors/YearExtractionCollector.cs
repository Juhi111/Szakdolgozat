using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Occurrences;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Collectors;

/// <summary>Az EXTRACT/date_part évkinyerés közvetlen összehasonlításait gyűjti.</summary>
public class YearExtractionCollector : CollectorBase<FuncCall>
{
    private readonly AstContextResolver contextResolver = new();

    /// <summary>Az évkinyeréshez megőrzi a külső összehasonlító operátort és a forráspozíciót.</summary>
    protected override void CollectNode(FuncCall function, NodeVisit context, SqlStatementSummary summary)
    {
        var clause = contextResolver.GetClause(context);

        if (clause is not (AstClause.Where or AstClause.JoinOn))
            return;

        string functionName = RewriteAst.GetFunctionName(function);
        if (functionName is not ("extract" or "date_part") || function.Args.Count != 2)
            return;

        var datePart = function.Args[0].AConst;

        if (datePart is null || datePart.Isnull ||
            !string.Equals(datePart.Sval?.Sval, "year", StringComparison.OrdinalIgnoreCase))
            return;

        var column = function.Args[1].ColumnRef;

        if (column is null || !AstColumnReferenceReader.TryRead(column, out string columnName, out string? qualifier))
            return;

        if (!TryReadComparison(function, context, out string comparisonOperator))
            return;

        summary.YearExtractionOccurrences.Add(new YearExtractionOccurrence
        {
            FunctionName = functionName,
            ColumnName = columnName,
            Qualifier = qualifier,
            ComparisonOperator = comparisonOperator,
            SourceOffset = function.Location >= 0 ? function.Location : null
        });
    }

    /// <summary>Csak az évkinyerést közvetlen operandusként tartalmazó beépített összehasonlítást fogadja el.</summary>
    private static bool TryReadComparison(FuncCall function, NodeVisit context, out string comparisonOperator)
    {
        comparisonOperator = string.Empty;

        if (context.Parent is not A_Expr comparison)
            return false;

        if (comparison.Kind != A_Expr_Kind.AexprOp || comparison.Name.Count != 1)
            return false;

        string? operatorName = comparison.Name[0].String?.Sval;

        if (operatorName is not ("=" or "<>" or "!=" or "<" or "<=" or ">" or ">="))
            return false;

        if (comparison.Lexpr is null || comparison.Rexpr is null)
            return false;

        bool isExtractionOnLeft = ReferenceEquals(comparison.Lexpr.FuncCall, function);

        if (!isExtractionOnLeft && !ReferenceEquals(comparison.Rexpr.FuncCall, function))
            return false;

        comparisonOperator = operatorName;
        return true;
    }
}
