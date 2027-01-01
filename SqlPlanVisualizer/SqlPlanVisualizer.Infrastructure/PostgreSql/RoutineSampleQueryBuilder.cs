using Google.Protobuf;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

internal sealed record RoutineSampleQuery(string Sql, IReadOnlyList<int> Parameters, string Description);

/// <summary>Az SQL szerkezetéből korlátos, egytáblás mintalekérdezést készít. Adatbázist nem ér el.</summary>
internal static class RoutineSampleQueryBuilder
{
    private const int SampleRows = 3;
    /// <summary>A mérhető SELECT közvetlen tábláiból és paraméterfeltételeiből kis mintavételi lekérdezéseket készít.</summary>
    internal static IEnumerable<RoutineSampleQuery> FindSources(RoutineSqlChange change, IReadOnlyList<RoutineInputParameter> parameters)
    {
        var parsed = new PostgreSqlQueryParser().Parse(change.Suggestion.OriginalSql);
        var ctes = SqlTableReferences.CteRelations(parsed);
        foreach (var scope in RewriteAst.QueryScopes(parsed))
        {
            var relations = RewriteAst.DirectRelations(scope);
            if (relations is null) continue;
            foreach (var relation in relations)
            {
                if (ctes.Contains(relation)) continue;
                var map = FindParameterExpressions(scope, relations, relation, change.InputBindings, parameters);
                if (map.Count > 0)
                    yield return BuildSource(scope, relations, relation, map, parameters);
            }
        }
    }

    /// <summary>A feltételben összehasonlított oszlopot keresi meg a paraméterhez, a nyílt határok és dátumok igazításával.</summary>
    private static Dictionary<int, Node> FindParameterExpressions(SelectStmt scope, IReadOnlyList<RangeVar> relations,
        RangeVar relation, IReadOnlyDictionary<int, int> bindings, IReadOnlyList<RoutineInputParameter> parameters)
    {
        var local = new[] { relation };
        var map = new Dictionary<int, Node>();
        foreach (var node in RewriteAst.Predicates(scope))
        {
            var originalPredicate = YearRangeRewriteRule.OriginalYearPredicate(DateCastRangeRewriteRule.OriginalDatePredicate(node));
            if (originalPredicate.AExpr is not { } expression) continue;
            if (expression.Kind == A_Expr_Kind.AexprBetween && expression.Rexpr?.List is { Items.Count: 2 } bounds)
            {
                AddComparison(bounds.Items[0], expression.Lexpr, ">=");
                AddComparison(bounds.Items[1], expression.Lexpr, "<=");
            }
            else if (RewriteAst.Op(expression) is "=" or ">=" or "<=" or ">" or "<")
            {
                string op = RewriteAst.Op(expression);
                if (!AddComparison(expression.Rexpr, expression.Lexpr, op))
                    AddComparison(expression.Lexpr, expression.Rexpr, RewriteAst.ReverseComparison(op));
            }
            else if (expression.Kind is A_Expr_Kind.AexprLike or A_Expr_Kind.AexprIlike &&
                expression.Name.Count == 1 && expression.Name[0].String?.Sval is "~~" or "~~*")
            {
                Node? pattern = expression.Rexpr;
                Node? column = expression.Lexpr;
                string? caseFunction = column?.FuncCall is { Args.Count: 1 } call && RewriteAst.GetFunctionName(call) is "lower" or "upper"
                    ? RewriteAst.GetFunctionName(call) : null;
                if (TryPatternParameter(pattern, bindings, caseFunction, out int index) && column is not null &&
                    SampleExpression(column, relations) && LocalColumns(column, local) &&
                    RoutineSelectPreparation.TryReadType(parameters[index].SqlType, out var type) && IsPatternTextType(type))
                    map.TryAdd(index, EscapeLikeSample(column));
            }
        }
        return map;

        bool AddComparison(Node? parameter, Node? column, string op)
        {
            if (parameter?.FuncCall is { Args.Count: 1 } pFunc && column?.FuncCall is { Args.Count: 1 } cFunc &&
                RewriteAst.GetFunctionName(pFunc) is "lower" or "upper" && RewriteAst.GetFunctionName(pFunc) == RewriteAst.GetFunctionName(cFunc))
            {
                parameter = pFunc.Args[0];
                column = cFunc.Args[0];
            }
            if (!TryParameter(parameter, bindings, out int index) || column is null ||
                !SampleExpression(column, relations) || !LocalColumns(column, local) ||
                !RoutineSelectPreparation.TryReadType(parameters[index].SqlType, out var type)) return false;
            if (map.ContainsKey(index)) return true;
            Node value = column.Clone();
            if (op is "<" or ">")
            {
                string typeName = type.Names[^1].String.Sval;
                if (typeName is not ("int2" or "int4" or "int8" or "numeric" or "float4" or "float8" or "date" or "timestamp" or "timestamptz")) return false;
                var typed = new Node { TypeCast = new() { Arg = value, TypeName = type } };
                Node step = typeName is "timestamp" or "timestamptz" ? PgAst.Expression("INTERVAL '1 day'") : PgAst.Const(1).AsNode();
                value = PgAst.Op(op == "<" ? "+" : "-", typed.Clone(), step.Clone()).AsNode();
            }
            map[index] = value;
            return true;
        }
    }

    /// <summary>Egy táblára szűkített, legfeljebb három sort kérő lekérdezést épít; csak helyben értelmezhető szűréseket tart meg.</summary>
    private static RoutineSampleQuery BuildSource(SelectStmt scope, IReadOnlyList<RangeVar> relations, RangeVar relation,
        Dictionary<int, Node> map, IReadOnlyList<RoutineInputParameter> parameters)
    {
        var local = new[] { relation };
        var select = PgAst.Select([], from: relation.Clone());
        select.LimitCount = PgAst.Const(SampleRows).AsNode();
        select.LimitOption = LimitOption.Count;
        var indexes = map.Keys.Order().ToArray();
        foreach (int index in indexes)
        {
            RoutineSelectPreparation.TryReadType(parameters[index].SqlType, out var type);
            var typed = new Node { TypeCast = new() { Arg = map[index].Clone(), TypeName = type } };
            var textValue = new Node { TypeCast = new() { Arg = typed, TypeName = TextType() } };
            select.TargetList.Add(new Node { ResTarget = new() { Val = textValue } });
        }
        // Az egy táblához tartozó egyszerű szűrések megmaradnak. JOIN-t, alkérdést és összesítést nem másolunk a mintába.
        var filters = RewriteAst.Conjuncts(scope.WhereClause).Where(n => SampleExpression(n, relations) &&
            LocalColumns(n, local)).Select(n => n.Clone()).ToList();
        foreach (var value in map.Values) filters.Add(new Node { NullTest = new() { Arg = value.Clone(), Nulltesttype = NullTestType.IsNotNull } });
        select.WhereClause = filters.Count == 0 ? null : filters.Count == 1 ? filters[0] : PgAst.And(filters.ToArray()).AsNode();
        string sql = select.Deparse().GetValueOrThrow();
        RoutineSelectSafetyGuard.ValidateSyntax(sql);
        return new(sql, indexes, "Minta: " + (relation.Schemaname.Length > 0 ? relation.Schemaname + "." : "") + relation.Relname);
    }

    /// <summary>Típuskonverziókon át is felismeri a tesztbemenethez kötött paramétert.</summary>
    internal static bool TryParameter(Node? node, IReadOnlyDictionary<int, int> bindings, out int index)
    {
        while (node?.TypeCast is { } cast) node = cast.Arg;
        index = -1;
        return node?.ParamRef is { } parameter && bindings.TryGetValue(parameter.Number, out index);
    }

    /// <summary>A támogatott LIKE/ILIKE mintából az egyetlen szöveges paramétert azonosítja; összetett mintát nem találgat.</summary>
    private static bool TryPatternParameter(Node? node, IReadOnlyDictionary<int, int> bindings, string? caseFunction, out int index)
    {
        int found = -1, count = 0;
        bool valid = Visit(node);
        index = found;
        return valid && count == 1;

        bool Visit(Node? part)
        {
            while (part?.TypeCast is { } cast)
            {
                if (!IsPatternTextType(cast.TypeName)) return false;
                part = cast.Arg;
            }
            if (part?.ParamRef is { } parameter && bindings.TryGetValue(parameter.Number, out int binding))
            {
                found = binding;
                return ++count == 1;
            }
            // A paraméter kis-/nagybetűs alakját csak az oszlop ugyanilyen átalakításához rendeljük hozzá.
            if (caseFunction is not null && part?.FuncCall is { Args.Count: 1 } call && RewriteAst.GetFunctionName(call) == caseFunction)
                return Visit(call.Args[0]);
            if (part?.AExpr is { } concat && RewriteAst.Op(concat) == "||")
                return Visit(concat.Lexpr) && Visit(concat.Rexpr);
            // Csak a helyettesítő elő-/utótagot ismerjük fel; fix szövegrészeket nem próbálunk visszafejteni.
            return RewriteAst.Text(part, out string text) && text.All(c => c == '%');
        }
    }

    /// <summary>A LIKE-minta paraméterénél csak a megengedett beépített szövegtípust fogadja el.</summary>
    private static bool IsPatternTextType(PgSqlParser.TypeName type)
    {
        var names = type.Names.Select(n => n.String?.Sval).ToArray();
        return type.ArrayBounds.Count == 0 && type.Typmods.Count == 0 &&
            (names.Length == 1 || names.Length == 2 && names[0] == "pg_catalog") && names[^1] is "text" or "varchar";
    }

    /// <summary>A mintaoszlopban lévő százalékot, aláhúzást és backslasht LIKE-literálként escape-eli.</summary>
    private static Node EscapeLikeSample(Node column)
    {
        Node value = new() { TypeCast = new() { Arg = column.Clone(), TypeName = TextType() } };
        // A LIKE escape-elése és az SQL-literál idézése külön lépés. A mintában szereplő %, _ és \ szó szerint értendő.
        foreach (string character in new[] { "\\", "%", "_" })
        {
            value = PgAst.Call(["pg_catalog", "replace"], value, PgAst.Const(character), PgAst.Const("\\" + character)).AsNode();
        }
        return value;
    }
    /// <summary>Csak helyi oszlopokra és ismert egyszerű függvényekre épülő kifejezést enged mintaforrásként használni.</summary>
    private static bool SampleExpression(Node? node, IReadOnlyList<RangeVar> relations) => node is not null &&
        !RewriteAst.Contains(node, x => x is ParamRef or SubLink or SelectStmt || x is FuncCall call &&
            RewriteAst.GetFunctionName(call) is not ("date" or "timestamp" or "timestamptz" or "extract" or "date_part" or "date_trunc" or "lower" or "upper")) &&
        RewriteAst.Contains(node, x => x is ColumnRef) && LocalColumns(node, relations);

    /// <summary>Ellenőrzi, hogy minden oszlophivatkozás egyértelműen a vizsgált közvetlen táblákhoz tartozik-e.</summary>
    private static bool LocalColumns(IMessage node, IReadOnlyList<RangeVar> relations)
    {
        foreach (var entry in (new SelectStmt { WhereClause = node.AsNode() }).Walk())
        {
            if (entry.Node is not ColumnRef column) continue;
            var fields = column.Fields.Select(n => n.String?.Sval).ToArray();
            if (fields.Any(field => field is null)) return false;
            bool matchesRelation = fields.Length switch
            {
                1 => relations.Count == 1,
                2 => relations.Any(relation => fields[0] == (relation.Alias?.Aliasname ?? relation.Relname)),
                3 => relations.Any(relation => relation.Alias is null && fields[0] == relation.Schemaname && fields[1] == relation.Relname),
                _ => false
            };
            if (!matchesRelation) return false;
        }
        return true;
    }

    private static PgSqlParser.TypeName TextType() => Parser.ParseTypeName("pg_catalog.text").GetValueOrThrow();
}
