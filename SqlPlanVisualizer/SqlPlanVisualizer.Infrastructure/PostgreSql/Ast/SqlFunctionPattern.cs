using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

internal static class SqlFunctionPattern
{
    /// <summary>Csak a sima, argumentum nélküli beépített random() hívást ismeri fel, aggregált vagy ablakos alak nélkül.</summary>
    internal static bool IsRandom(FuncCall? function) => function is not null &&
        (function.Funcname.Count == 1 && function.Funcname[0].String?.Sval == "random" ||
         function.Funcname.Count == 2 && function.Funcname[0].String?.Sval == "pg_catalog" && function.Funcname[1].String?.Sval == "random") &&
        function.Args.Count == 0 && function.Over is null && function.AggFilter is null &&
        !function.AggStar && !function.AggDistinct && !function.AggWithinGroup && function.AggOrder.Count == 0;
}
