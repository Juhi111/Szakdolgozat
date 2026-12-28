using System.Data;
using Google.Protobuf;
using Npgsql;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Kis táblamintákból javasol tesztértékeket. Az eredeti SELECT-et és a rutint nem futtatja.</summary>
internal sealed class RoutineParameterSuggestionService
{
    private const int SampleRows = 3;
    private const int MaxCandidates = 24;
    private const string DefaultLimitValue = "10";
    private const int SampleTimeoutSeconds = 2;
    private const int SampleLockTimeoutSeconds = 1;
    private const int MaxSources = 12;
    private const int MaxNotices = 3;
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(30);
    private sealed record Source(string Sql, IReadOnlyList<int> Parameters, string Description);

    internal async Task<RoutineTestValueSuggestions> SuggestAsync(RoutineOptimizationPlan plan, IReadOnlyList<string> currentArguments,
        DatabaseConnectionOptions options, string password, IProgress<string>? progress, CancellationToken token, bool preserveExisting = false)
    {
        token.ThrowIfCancellationRequested();
        if (plan.Parameters.Count == 0) return new([], "Ennek a rutinnak nincs bemeneti paramétere.");
        if (currentArguments.Count != plan.Parameters.Count) throw new ArgumentException("A paraméterlista megváltozott. Töltsd be újra a rutint.");
        var changes = plan.Changes.Where(change => change.CanTest).ToArray();
        if (changes.Length == 0) return new([], "Nincs önállóan futtatható SELECT, amelyhez tesztértéket kereshetnénk.");
        var seeds = ReadSeeds(plan, currentArguments);
        var fixedIndexes = preserveExisting
            ? Enumerable.Range(0, currentArguments.Count).Where(i => !string.IsNullOrWhiteSpace(currentArguments[i])).ToHashSet()
            : new HashSet<int>();
        foreach (int index in fixedIndexes) seeds[index] = currentArguments[index];
        var sources = changes.SelectMany(change => FindSources(change, plan.Parameters))
            .DistinctBy(source => (source.Sql, string.Join(",", source.Parameters)))
            .Take(MaxSources).ToArray();
        if (sources.Length == 0 && seeds.Any(value => value is null))
            return new([], "A hiányzó paraméterekhez nem található egyértelmű tábla–oszlop kapcsolat. Adj meg tesztértéket kézzel.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(SearchTimeout);
        var workToken = deadline.Token;
        var notes = new List<string>();
        var choices = new List<IReadOnlyDictionary<int, string>>();
        RoutineTestValueSuggestions? found = null;
        try
        {
            await using var connection = await PostgreSqlConnectionStringFactory.OpenAsync(PostgreSqlConnectionStringFactory.Create(options, password), workToken);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, workToken);
            await Execute($"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '{SampleTimeoutSeconds}s'; SET LOCAL lock_timeout = '{SampleLockTimeoutSeconds}s'; SET LOCAL DateStyle = 'ISO, YMD'; SET LOCAL standard_conforming_strings = on", connection, transaction, workToken);
            await PostgreSqlSessionSetup.SetSearchPathAsync(options.Schema, connection, transaction, workToken, requireUsage: true);
            // Csak a ténylegesen futtatott kis mintát ellenőrizzük; a teljes SELECT vizsgálata a mérés feladata.
            foreach (var source in sources)
            {
                workToken.ThrowIfCancellationRequested();
                progress?.Report("Tesztértékek keresése: " + source.Description);
                await transaction.SaveAsync("sample", workToken);
                try
                {
                    await RoutineSelectSafetyGuard.ValidateEnvironmentAsync(source.Sql, source.Sql, options.Schema, connection, transaction, workToken);
                    await using var command = new NpgsqlCommand(source.Sql, connection, transaction);
                    await using var reader = await command.ExecuteReaderAsync(workToken);
                    while (await reader.ReadAsync(workToken))
                    {
                        var values = new Dictionary<int, string>();
                        for (int i = 0; i < source.Parameters.Count; i++)
                            if (!reader.IsDBNull(i)) values[source.Parameters[i]] = Literal(reader.GetString(i), plan.Parameters[source.Parameters[i]].SqlType);
                        if (values.Count == source.Parameters.Count) choices.Add(values);
                    }
                }
                catch (PostgresException ex) when (ex.SqlState is "57014" or "55P03" or "22003" or "22007" or "22008" or "22P02" or "22012" or "42883" or "42804")
                {
                    await transaction.RollbackAsync("sample", workToken);
                    notes.Add(DescribeFailure(ex.SqlState, "Adatmintavétel", SampleTimeoutSeconds));
                }
                var sampled = choices.SelectMany(choice => choice.Keys).ToHashSet();
                if (sources.All(candidate => candidate.Parameters.All(sampled.Contains)))
                {
                    var suggestion = BuildSuggestions(plan, seeds, choices, notes, fixedIndexes);
                    if (suggestion.Cases.Count > 0) { found = suggestion; break; }
                }
            }
            await transaction.RollbackAsync(workToken);
            return found ?? BuildSuggestions(plan, seeds, choices, notes, fixedIndexes);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            notes.Add($"A mintakeresés {SearchTimeout.TotalSeconds:0} másodperces ideje lejárt. Az addig összegyűjtött értékeket megtartottuk.");
            return found ?? BuildSuggestions(plan, seeds, choices, notes, fixedIndexes);
        }
    }

    private static RoutineTestValueSuggestions BuildSuggestions(RoutineOptimizationPlan plan, string?[] seeds,
        IReadOnlyList<IReadOnlyDictionary<int, string>> choices, IReadOnlyList<string> notes, HashSet<int> fixedIndexes)
    {
        foreach (var candidate in Candidates(seeds, choices, fixedIndexes))
        {
            var arguments = candidate.Select(value => value!).ToArray();
            try
            {
                RoutineSelectPreparation.ReadValues(plan.Parameters, arguments);
            }
            catch (ArgumentException)
            {
                continue;
            }
            return new([new("Javasolt 1.", arguments)], AddNotes("", notes));
        }

        string missing = string.Join(", ", plan.Parameters
            .Where((_, i) => seeds[i] is null && !choices.Any(choice => choice.ContainsKey(i)))
            .Select(parameter => parameter.Name));
        string message = missing.Length > 0
            ? $"Nem állt össze teljes teszteset. Add meg kézzel: {missing}, majd kérj új javaslatot."
            : "A kis adatmintából nem állt össze teljes teszteset. Adj meg néhány kiinduló értéket kézzel.";
        return new([], AddNotes(message, notes));
    }

    private static string AddNotes(string message, IReadOnlyList<string> notes)
        => string.Join(" ", new[] { message }.Concat(notes.Distinct().Take(MaxNotices)).Where(value => value.Length > 0));

    private static string DescribeFailure(string state, string operation, int timeoutSeconds) => operation + ": " + (state switch
    {
        "57014" => $"a minta lekérése {timeoutSeconds} másodperc alatt nem fejeződött be. Adj meg értéket kézzel, vagy próbáld újra.",
        "55P03" => "egy táblát másik művelet foglal. Próbáld újra később.",
        "22012" => "a lekérdezés nullával osztásba futott. Ellenőrizd a számítást és a kiinduló értékeket.",
        "22003" => "egy szám nem fér el a várt típusban. Adj meg más kiinduló értéket.",
        "22007" or "22008" or "22P02" => "egy értéket nem sikerült a várt dátummá vagy más adattípussá alakítani. Ellenőrizd a kiinduló értékek formáját.",
        _ => "az egyik művelethez nem megfelelő típusú érték került. Ellenőrizd a paramétereket és a lekérdezés típusait."
    });

    private static string?[] ReadSeeds(RoutineOptimizationPlan plan, IReadOnlyList<string> current)
    {
        var seeds = new string?[plan.Parameters.Count];
        var parsed = new PostgreSqlQueryParser().Parse(plan.Source.Definition);
        var inputs = parsed.Stmts[0].Stmt.CreateFunctionStmt.Parameters.Select(n => n.FunctionParameter)
            .Where(p => p.Mode is not (FunctionParameterMode.FuncParamOut or FunctionParameterMode.FuncParamTable)).ToArray();
        for (int i = 0; i < seeds.Length; i++)
        {
            string? value = string.IsNullOrWhiteSpace(current[i]) ? null : current[i];
            if (value is null && inputs[i].Defexpr?.AConst is not null) value = inputs[i].Defexpr.Deparse().GetValueOrThrow();
            if (value is not null)
            {
                // A mintakeresés nem értékeli ki a felhasználó által megadott SQL-kifejezéseket és az alapérték-kifejezéseket.
                RoutineSelectPreparation.ReadValues([plan.Parameters[i]], [value]);
                seeds[i] = value;
            }
        }
        foreach (var change in plan.Changes.Where(c => c.CanTest))
        {
            foreach (var scope in RewriteAst.QueryScopes(new PostgreSqlQueryParser().Parse(change.Suggestion.OriginalSql)))
            {
                if (TryParameter(scope.LimitCount, change.InputBindings, out int limit) &&
                    (seeds[limit] is null || !long.TryParse(seeds[limit], out long count) || count <= 0))
                    seeds[limit] = DefaultLimitValue; // Az ismert LIMIT kis pozitív próbaértéket kap; szűrési értéket nem találgatunk.
            }
        }
        return seeds;
    }

    private static IEnumerable<Source> FindSources(RoutineSqlChange change, IReadOnlyList<RoutineInputParameter> parameters)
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
                string? caseFunction = column?.FuncCall is { Args.Count: 1 } call && RewriteAst.Name(call) is "lower" or "upper"
                    ? RewriteAst.Name(call) : null;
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
                RewriteAst.Name(pFunc) is "lower" or "upper" && RewriteAst.Name(pFunc) == RewriteAst.Name(cFunc))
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

    private static Source BuildSource(SelectStmt scope, IReadOnlyList<RangeVar> relations, RangeVar relation,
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

    private static bool TryParameter(Node? node, IReadOnlyDictionary<int, int> bindings, out int index)
    {
        while (node?.TypeCast is { } cast) node = cast.Arg;
        index = -1;
        return node?.ParamRef is { } parameter && bindings.TryGetValue(parameter.Number, out index);
    }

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
            if (caseFunction is not null && part?.FuncCall is { Args.Count: 1 } call && RewriteAst.Name(call) == caseFunction)
                return Visit(call.Args[0]);
            if (part?.AExpr is { } concat && RewriteAst.Op(concat) == "||")
                return Visit(concat.Lexpr) && Visit(concat.Rexpr);
            // Csak a helyettesítő elő-/utótagot ismerjük fel; fix szövegrészeket nem próbálunk visszafejteni.
            return RewriteAst.Text(part, out string text) && text.All(c => c == '%');
        }
    }

    private static bool IsPatternTextType(PgSqlParser.TypeName type)
    {
        var names = type.Names.Select(n => n.String?.Sval).ToArray();
        return type.ArrayBounds.Count == 0 && type.Typmods.Count == 0 &&
            (names.Length == 1 || names.Length == 2 && names[0] == "pg_catalog") && names[^1] is "text" or "varchar";
    }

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
    private static bool SampleExpression(Node? node, IReadOnlyList<RangeVar> relations) => node is not null &&
        !RewriteAst.Contains(node, x => x is ParamRef or SubLink or SelectStmt || x is FuncCall call &&
            RewriteAst.Name(call) is not ("date" or "timestamp" or "timestamptz" or "extract" or "date_part" or "date_trunc" or "lower" or "upper")) &&
        RewriteAst.Contains(node, x => x is ColumnRef) && LocalColumns(node, relations);

    private static bool LocalColumns(IMessage node, IReadOnlyList<RangeVar> relations)
    {
        bool valid = true;
        foreach (var entry in (new SelectStmt { WhereClause = node.AsNode() }).Walk())
        {
            if (entry.Node is not ColumnRef column) continue;
            var fields = column.Fields.Select(n => n.String?.Sval).ToArray();
            if (fields.Any(f => f is null) || !relations.Any(r => fields.Length == 1 && relations.Count == 1 ||
                fields.Length == 2 && fields[0] == (r.Alias?.Aliasname ?? r.Relname) ||
                fields.Length == 3 && r.Alias is null && fields[0] == r.Schemaname && fields[1] == r.Relname)) valid = false;
        }
        return valid;
    }


    // Lusta keresés: csak az első típushelyes teljes jelöltig járjuk be az alternatívákat.
    internal static IEnumerable<string?[]> Candidates(string?[] seeds, IReadOnlyList<IReadOnlyDictionary<int, string>> choices, HashSet<int> fixedIndexes)
    {
        var groups = choices.GroupBy(choice => string.Join(",", choice.Keys.Order()))
            .OrderByDescending(group => group.First().Count)
            .Select(group => group.DistinctBy(choice => string.Join("\0", choice.OrderBy(pair => pair.Key).Select(pair => pair.Key + ":" + pair.Value))).ToArray()).ToArray();
        int remaining = MaxCandidates * MaxSources;
        return Visit(0, (string?[])seeds.Clone(), fixedIndexes);

        IEnumerable<string?[]> Visit(int index, string?[] values, HashSet<int> covered)
        {
            if (--remaining < 0) yield break;
            if (index == groups.Length)
            {
                if (values.All(value => value is not null)) yield return values;
                yield break;
            }
            var group = groups[index];
            bool matched = false;
            if (!group[0].Keys.All(covered.Contains))
                foreach (var choice in group)
                {
                    if (choice.Any(pair => covered.Contains(pair.Key) && values[pair.Key] != pair.Value)) continue;
                    matched = true;
                    var next = (string?[])values.Clone();
                    foreach (var pair in choice) next[pair.Key] = pair.Value;
                    foreach (var candidate in Visit(index + 1, next, covered.Concat(choice.Keys).ToHashSet())) yield return candidate;
                }
            if (!matched)
                foreach (var candidate in Visit(index + 1, values, covered)) yield return candidate;
        }
    }
    private static string Literal(string value, string sqlType)
    {
        RoutineSelectPreparation.TryReadType(sqlType, out var type);
        string name = type.Names[^1].String.Sval;
        if (name is "int2" or "int4" or "int8" or "numeric" or "float4" or "float8" &&
            System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?\z")) return value;
        if (name == "bool" && value is "true" or "false") return value;
        return value.Contains('\\') ? "E'" + value.Replace("\\", "\\\\").Replace("'", "\\'") + "'" : "'" + value.Replace("'", "''") + "'";
    }
    private static PgSqlParser.TypeName TextType() => Parser.ParseTypeName("pg_catalog.text").GetValueOrThrow();
    private static async Task Execute(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(token);
    }
}
