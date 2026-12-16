using System.Globalization;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A dátumos átírások közös tartományképzése és paraméterkezelése.</summary>
internal static class DatePredicate
{
    // Csak ismert típusú paramétereket kezel: a puszta $1 nem igazol dátum- vagy egésztípust.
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

    // Csak a korábbi generátor pontos CASE-kimenetét bontjuk ki; a felhasználó egyedi feltételeit nem egyszerűsítjük.
    public static Node OriginalGuardedPredicate(Node predicate, Func<Node, Node?> buildLegacy, params string[] types)
    {
        if (predicate.CaseExpr is not { Arg: null, Args.Count: 1, Defresult: not null } guarded)
            return predicate;
        var expected = buildLegacy(guarded.Defresult);
        return expected?.CaseExpr is not null && ComparableSql(predicate, types) == ComparableSql(expected, types)
            ? guarded.Defresult : predicate;
    }

    private static string ComparableSql(Node predicate, string[] types)
    {
        var copy = predicate.Clone();
        var canonicalTypes = types.ToDictionary(type => type, type => RewriteAst.Expression($"NULL::pg_catalog.{type}").TypeCast.TypeName);
        var nodes = new List<Node>();
        new PostgreSqlAstWalker().Walk(copy, 1, entry => { if (entry.Node is Node node) nodes.Add(node); });
        foreach (var node in nodes)
            if (node.TypeCast is { } cast)
                foreach (var type in canonicalTypes)
                    if (RewriteAst.Type(cast.TypeName, type.Key))
                    {
                        // Újragyűjtéskor a rutin deklarált paramétertípusa ismét rákerülhet a már típusos kifejezésre.
                        while (cast.Arg.TypeCast is { } inner && RewriteAst.Type(inner.TypeName, type.Key))
                            cast.Arg = inner.Arg;
                        cast.TypeName = type.Value.Clone();
                        break;
                    }
        var select = RewriteAst.Parse("SELECT 1 WHERE TRUE");
        select.Stmts[0].Stmt.SelectStmt.WhereClause = copy;
        return RoutineSqlPreparation.Deparse(select);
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
