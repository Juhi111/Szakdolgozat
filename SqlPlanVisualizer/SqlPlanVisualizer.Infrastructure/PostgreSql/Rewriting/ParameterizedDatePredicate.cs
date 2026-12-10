using System.Globalization;
using PgSqlParser;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Csak ismert típusú paramétereket kezel: a puszta $1 nem igazol dátum- vagy egésztípust.</summary>
internal static class ParameterizedDatePredicate
{
    public static bool TryParameter(Node? node, string[] allowedTypes, out string sql)
    {
        sql = "";
        if (node?.TypeCast is not { } cast)
            return false;
        string? type = allowedTypes.FirstOrDefault(name => RewriteAst.Type(cast.TypeName, name));
        if (type is null)
            return false;
        Node value = cast.Arg;
        while (value.TypeCast is { } repeated && RewriteAst.Type(repeated.TypeName, type))
            value = repeated.Arg;
        if (value.ParamRef is not { Number: > 0 } parameter)
            return false;
        sql = "$" + parameter.Number.ToString(CultureInfo.InvariantCulture) + "::pg_catalog." + type;
        return true;
    }

    public static Node Guard(Node original, string condition, string range)
    {
        // Az eredeti feltétel megtartása a NULL és a szokatlan bemenetek viselkedését is megőrzi.
        var result = RewriteAst.Expression($"CASE WHEN {condition} THEN ({range}) ELSE FALSE END");
        result.CaseExpr.Defresult = original.Clone();
        return result;
    }

    public static string Range(string column, string op, string lower, string upper) => op switch
    {
        "=" => $"{column} >= {lower} AND {column} < {upper}",
        "<>" => $"{column} < {lower} OR {column} >= {upper}",
        ">=" => $"{column} >= {lower}",
        ">" => $"{column} >= {upper}",
        "<" => $"{column} < {lower}",
        _ => $"{column} < {upper}"
    };
}
