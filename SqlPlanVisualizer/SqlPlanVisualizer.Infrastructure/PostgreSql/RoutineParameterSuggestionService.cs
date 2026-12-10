using System.Data;
using Google.Protobuf;
using Npgsql;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Kevés valós sorból keres tesztértékeket, majd az eredeti SELECT-en ellenőrzi a találatot. Rutint nem hív.</summary>
internal sealed class RoutineParameterSuggestionService
{
    private const int SampleRows = 12;
    private const int MaxCandidates = 24;
    private const int MaxSuggestions = 3;
    private const int SampleTimeoutSeconds = 2;
    private const int ProbeTimeoutSeconds = 5;
    private sealed record Source(string Sql, IReadOnlyList<int> Parameters, string Description);
    private sealed record Choice(IReadOnlyDictionary<int, string> Values, string Description);
    private sealed record Candidate(string?[] Arguments, string Description);

    internal async Task<RoutineTestValueSuggestions> SuggestAsync(RoutineOptimizationPlan plan, IReadOnlyList<string> currentArguments,
        DatabaseConnectionOptions options, string password, IProgress<string>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (plan.Parameters.Count == 0) return new([], "Ennek a rutinnak nincs bemeneti paramétere.");
        if (currentArguments.Count != plan.Parameters.Count) throw new ArgumentException("A paraméterlista megváltozott. Töltsd be újra a rutint.");
        var changes = plan.Changes.Where(change => change.CanTest).ToArray();
        if (changes.Length == 0) return new([], "Nincs önállóan futtatható SELECT, amelyhez tesztértéket kereshetnénk.");
        var seeds = ReadSeeds(plan, currentArguments);
        var sources = changes.SelectMany(change => FindSources(change, plan.Parameters)).DistinctBy(source => source.Sql).Take(12).ToArray();
        if (sources.Length == 0 && seeds.Any(value => value is null))
            return new([], "A hiányzó paraméterekhez nem található egyértelmű tábla–oszlop kapcsolat. Adj meg tesztértéket kézzel.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var workToken = deadline.Token;
        var notes = new List<string>();
        var found = new List<RoutineSuggestedTestCase>();
        try
        {
            await using var connection = new NpgsqlConnection(PostgreSqlConnectionStringFactory.Create(options, password));
            await connection.OpenAsync(workToken);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, workToken);
            await Execute($"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '{SampleTimeoutSeconds}s'; SET LOCAL lock_timeout = '1s'; SET LOCAL DateStyle = 'ISO, YMD'; SET LOCAL standard_conforming_strings = on", connection, transaction, workToken);
            await using (var setup = new NpgsqlCommand("SELECT pg_catalog.set_config('search_path', 'pg_catalog, ' || pg_catalog.quote_ident($1) || ', pg_temp', true) FROM pg_catalog.pg_namespace WHERE nspname=$1 AND pg_catalog.has_schema_privilege(oid, 'USAGE')", connection, transaction))
            {
                setup.Parameters.AddWithValue(options.Schema);
                if (await setup.ExecuteScalarAsync(workToken) is not string) throw new InvalidOperationException("A kijelölt séma nem érhető el.");
            }
            // Mintaolvasás előtt minden eredeti lekérdezést ellenőrzünk, a katalógusobjektumok mögötti függvényekkel együtt.
            foreach (var change in changes)
                await RoutineSelectSafetyGuard.ValidateEnvironmentAsync(change.Suggestion.OriginalSql, change.Suggestion.OriginalSql,
                    options.Schema, connection, transaction, workToken, change.UnqualifiedInputNames);

            var choices = new List<Choice>();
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
                        if (values.Count == source.Parameters.Count) choices.Add(new(values, source.Description));
                    }
                }
                catch (PostgresException ex) when (ex.SqlState is "57014" or "55P03" or "22003" or "22007" or "22008" or "22P02" or "22012" or "42883" or "42804")
                {
                    await transaction.RollbackAsync("sample", workToken);
                    notes.Add(DescribeFailure(ex.SqlState, "Adatmintavétel", SampleTimeoutSeconds));
                }
            }
            var candidates = Combine(seeds, choices).ToArray();
            if (candidates.Length == 0)
            {
                string missing = string.Join(", ", plan.Parameters.Where((_, i) => seeds[i] is null && !choices.Any(choice => choice.Values.ContainsKey(i))).Select(p => p.Name));
                string message = missing.Length > 0 ? $"Ezekhez a paraméterekhez adj meg értéket kézzel: {missing}. A többit az adatokból próbáljuk kitölteni." :
                    "A korlátozott adatmintában nem találtunk használható értékeket. Adj meg más kiinduló tesztértékeket.";
                return new([], AddNotes(message, notes));
            }
            // Az összesítést és rendezést az első sor előtt is el kell végezni. A teljes SELECT több időt kap, a teljes keresés továbbra is legfeljebb 30 másodperc.
            await Execute($"SET LOCAL statement_timeout = '{ProbeTimeoutSeconds}s'", connection, transaction, workToken);
            int checkedCount = 0;
            foreach (var candidate in candidates)
            {
                workToken.ThrowIfCancellationRequested();
                progress?.Report($"Javasolt tesztértékek ellenőrzése: {++checkedCount}/{candidates.Length}…");
                var arguments = candidate.Arguments.Select(value => value!).ToArray();
                IReadOnlyList<Node> values;
                try { values = RoutineSelectPreparation.ReadValues(plan.Parameters, arguments); }
                catch (ArgumentException) { continue; }
                var nonEmpty = new List<int>();
                foreach (var change in changes)
                {
                    string sql = RoutineSelectPreparation.Bind(change.Suggestion.OriginalSql, change.InputBindings, values).Trim().TrimEnd(';');
                    await transaction.SaveAsync("probe", workToken);
                    try
                    {
                        // Egy valódi eredménysort kérünk le: az EXISTS elfedhetné egy nem használt kimeneti kifejezés hibáját.
                        await using var command = new NpgsqlCommand($"SELECT * FROM ({sql}) AS spv_probe LIMIT 1", connection, transaction);
                        await using var reader = await command.ExecuteReaderAsync(workToken);
                        if (await reader.ReadAsync(workToken)) nonEmpty.Add(change.Number);
                    }
                    catch (PostgresException ex) when (ex.SqlState is "57014" or "55P03" or "22003" or "22007" or "22008" or "22P02" or "22012" or "42883" or "42804")
                    {
                        await transaction.RollbackAsync("probe", workToken);
                        notes.Add(DescribeFailure(ex.SqlState, $"SELECT {change.Number}", ProbeTimeoutSeconds));
                    }
                }
                if (nonEmpty.Count == 0) continue;
                var suggestion = new RoutineSuggestedTestCase("Adatból javasolt", arguments, nonEmpty.ToArray(), candidate.Description);
                if (found.Count < MaxSuggestions) found.Add(suggestion);
                else
                {
                    int coverage = found.SelectMany(test => test.NonEmptySqlNumbers).Distinct().Count();
                    for (int i = 0; i < found.Count; i++)
                    {
                        int replacementCoverage = found.Where((_, index) => index != i).SelectMany(test => test.NonEmptySqlNumbers)
                            .Concat(nonEmpty).Distinct().Count();
                        if (replacementCoverage <= coverage) continue;
                        found[i] = suggestion;
                        break;
                    }
                }
                if (found.Count >= MaxSuggestions && changes.All(change => found.Any(test => test.NonEmptySqlNumbers.Contains(change.Number)))) break;
            }
            await transaction.RollbackAsync(workToken);
            string summary = found.Count > 0 ? $"{found.Count} tesztesetet találtunk, amely ad vissza sort. A javaslatot még ellenőrizni és mérni kell." :
                notes.Count > 0 ? "Nem készült igazolt teszteset: a keresés közben nem minden próbát tudtunk befejezni." :
                "A kipróbált értékekkel nem kaptunk vissza sort. Ez nem jelenti azt, hogy nincs megfelelő adat; próbálj más kiinduló értékeket.";
            return new(NumberCases(found), AddNotes(summary, notes));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(NumberCases(found), AddNotes(found.Count > 0 ? "A keresés 30 másodperces ideje lejárt. Az addig ellenőrzött teszteseteket megőriztük." :
                "A keresés 30 másodperces ideje lejárt; ez nem jelenti azt, hogy nincs találat. Adj meg néhány paramétert kézzel, majd próbáld újra.", notes));
        }
    }

    private static string AddNotes(string message, IReadOnlyList<string> notes)
        => string.Join(" ", new[] { message }.Concat(notes.Distinct().Take(3)));

    private static string DescribeFailure(string state, string operation, int timeoutSeconds) => operation + ": " + (state switch
    {
        "57014" => $"az ellenőrzés {timeoutSeconds} másodperc alatt nem fejeződött be. Ez nem üres eredményt jelent; kézzel megadott értékekkel külön mérést indíthatsz.",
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
            if (value is null && inputs[i].Defexpr?.AConst is not null) value = ExpressionSql(inputs[i].Defexpr);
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
                    seeds[limit] = "10"; // Az ismert LIMIT kis pozitív próbaértéket kap; szűrési értéket nem találgatunk.
            }
        }
        return seeds;
    }

    private static IEnumerable<Source> FindSources(RoutineSqlChange change, IReadOnlyList<RoutineInputParameter> parameters)
    {
        var parsed = new PostgreSqlQueryParser().Parse(change.Suggestion.OriginalSql);
        var ctes = RewriteAst.CteNames(parsed);
        foreach (var scope in RewriteAst.QueryScopes(parsed))
        {
            var relations = RewriteAst.DirectRelations(scope);
            if (relations is null || relations.Any(r => r.Schemaname.Length == 0 && ctes.Contains(r.Relname))) continue;
            if (scope.FromClause.Any(n => RewriteAst.Contains(n, x => x is ParamRef or SubLink))) continue;
            var map = new Dictionary<int, Node>();
            foreach (var (node, _) in RewriteAst.PredicateSlots(scope))
            {
                if (DateCastRangeRewriteRule.OriginalDatePredicate(node).AExpr is not { } expression) continue;
                if (expression.Kind == A_Expr_Kind.AexprBetween && expression.Rexpr?.List is { Items.Count: 2 } bounds &&
                    SampleExpression(expression.Lexpr, relations))
                {
                    Add(bounds.Items[0], expression.Lexpr, ">=");
                    Add(bounds.Items[1], expression.Lexpr, "<=");
                }
                else if (RewriteAst.Op(expression) is "=" or ">=" or "<=" or ">" or "<")
                {
                    string op = RewriteAst.Op(expression);
                    if (!Add(expression.Rexpr, expression.Lexpr, op))
                        Add(expression.Lexpr, expression.Rexpr, op switch { ">" => "<", "<" => ">", ">=" => "<=", "<=" => ">=", _ => op });
                }
            }
            if (map.Count == 0) continue;
            var sample = new PostgreSqlQueryParser().Parse("SELECT 1 LIMIT " + SampleRows);
            var select = sample.Stmts[0].Stmt.SelectStmt;
            select.FromClause.Add(scope.FromClause.Select(n => n.Clone()));
            select.TargetList.Clear();
            var indexes = map.Keys.Order().ToArray();
            foreach (int index in indexes)
            {
                RoutineSelectPreparation.TryReadType(parameters[index].SqlType, out var type);
                var projected = new Node { TypeCast = new() { Arg = map[index].Clone(), TypeName = type } };
                select.TargetList.Add(new Node { ResTarget = new() { Val = new Node { TypeCast = new() { Arg = projected, TypeName = TextType() } } } });
            }
            var filters = Conjuncts(scope.WhereClause).Where(n => !RewriteAst.Contains(n, x => x is ParamRef or SubLink or SelectStmt) &&
                LocalColumns(n, relations)).Select(n => n.Clone()).ToList();
            foreach (var value in map.Values) filters.Add(new Node { NullTest = new() { Arg = value.Clone(), Nulltesttype = NullTestType.IsNotNull } });
            if (filters.Count > 0) select.WhereClause = RewriteAst.And(filters);
            string sql = RoutineSqlPreparation.Deparse(sample);
            RoutineSelectSafetyGuard.ValidateSyntax(sql);
            yield return new(sql, indexes, "Minta: " + string.Join(", ", relations.Select(r => (r.Schemaname.Length > 0 ? r.Schemaname + "." : "") + r.Relname).Distinct()));

            bool Add(Node? parameter, Node? column, string op)
            {
                if (parameter?.FuncCall is { Args.Count: 1 } pFunc && column?.FuncCall is { Args.Count: 1 } cFunc &&
                    RewriteAst.Name(pFunc) is "lower" or "upper" && RewriteAst.Name(pFunc) == RewriteAst.Name(cFunc))
                { parameter = pFunc.Args[0]; column = cFunc.Args[0]; }
                if (!TryParameter(parameter, change.InputBindings, out int index) || column is null || !SampleExpression(column, relations) ||
                    !RoutineSelectPreparation.TryReadType(parameters[index].SqlType, out var type)) return false;
                if (map.ContainsKey(index)) return true;
                Node value = column.Clone();
                if (op is "<" or ">")
                {
                    string typeName = type.Names[^1].String.Sval;
                    if (typeName is not ("int2" or "int4" or "int8" or "numeric" or "float4" or "float8" or "date" or "timestamp" or "timestamptz")) return false;
                    var typed = new Node { TypeCast = new() { Arg = value, TypeName = type } };
                    Node step = typeName is "timestamp" or "timestamptz" ? RewriteAst.Expression("INTERVAL '1 day'") : RewriteAst.Expression("1");
                    value = RewriteAst.Binary(typed, op == "<" ? "+" : "-", step);
                }
                map[index] = value;
                return true;
            }
        }
    }

    private static bool TryParameter(Node? node, IReadOnlyDictionary<int, int> bindings, out int index)
    {
        while (node?.TypeCast is { } cast) node = cast.Arg;
        index = -1;
        return node?.ParamRef is { } parameter && bindings.TryGetValue(parameter.Number, out index);
    }
    private static bool SampleExpression(Node? node, IReadOnlyList<RangeVar> relations) => node is not null &&
        !RewriteAst.Contains(node, x => x is ParamRef or SubLink or SelectStmt || x is FuncCall call &&
            RewriteAst.Name(call) is not ("date" or "timestamp" or "timestamptz" or "extract" or "date_part" or "date_trunc" or "lower" or "upper")) &&
        RewriteAst.Contains(node, x => x is ColumnRef) && LocalColumns(node, relations);

    private static bool LocalColumns(IMessage node, IReadOnlyList<RangeVar> relations)
    {
        bool valid = true;
        new PostgreSqlAstWalker().Walk(node, 1, entry =>
        {
            if (entry.Node is not ColumnRef column) return;
            var fields = column.Fields.Select(n => n.String?.Sval).ToArray();
            if (fields.Any(f => f is null) || !relations.Any(r => fields.Length == 1 && relations.Count == 1 ||
                fields.Length == 2 && fields[0] == (r.Alias?.Aliasname ?? r.Relname) ||
                fields.Length == 3 && r.Alias is null && fields[0] == r.Schemaname && fields[1] == r.Relname)) valid = false;
        });
        return valid;
    }
    private static IEnumerable<Node> Conjuncts(Node? node) => node is null ? [] :
        node.BoolExpr is { Boolop: BoolExprType.AndExpr } boolean ? boolean.Args.SelectMany(Conjuncts) : [node];

    private static IEnumerable<Candidate> Combine(string?[] seeds, IReadOnlyList<Choice> choices)
    {
        var candidates = new List<Candidate> { new((string?[])seeds.Clone(), "Megadott értékek és a rutin alapértékei") };
        var covered = new HashSet<int>();
        foreach (var group in choices.GroupBy(c => string.Join(",", c.Values.Keys.Order())).OrderByDescending(g => g.First().Values.Count))
        {
            var keys = group.First().Values.Keys.ToArray();
            if (keys.All(covered.Contains)) continue;
            var values = group.DistinctBy(c => string.Join("\0", c.Values.OrderBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value))).Take(MaxCandidates).ToArray();
            var next = new List<Candidate>();
            foreach (var candidate in candidates)
            {
                foreach (var choice in values)
                {
                    if (choice.Values.Any(v => covered.Contains(v.Key) && candidate.Arguments[v.Key] != v.Value)) continue;
                    var args = (string?[])candidate.Arguments.Clone();
                    foreach (var value in choice.Values) args[value.Key] = value.Value;
                    next.Add(new(args, string.Join("; ", new[] { candidate.Description, choice.Description }.Where(s => s.Length > 0))));
                    if (next.Count >= MaxCandidates) break;
                }
                if (next.Count >= MaxCandidates) break;
            }
            if (next.Count > 0) candidates = next;
            covered.UnionWith(keys);
        }
        if (seeds.All(value => value is not null)) candidates.Add(new((string?[])seeds.Clone(), "A megadott tesztértékek"));
        return candidates.Where(c => c.Arguments.All(v => v is not null)).DistinctBy(c => string.Join("\0", c.Arguments)).Take(MaxCandidates);
    }
    private static IReadOnlyList<RoutineSuggestedTestCase> NumberCases(IReadOnlyList<RoutineSuggestedTestCase> cases)
        => cases.Select((test, index) => test with { Name = $"Adatból javasolt {index + 1}." }).ToArray();

    private static string Literal(string value, string sqlType)
    {
        RoutineSelectPreparation.TryReadType(sqlType, out var type);
        string name = type.Names[^1].String.Sval;
        if (name is "int2" or "int4" or "int8" or "numeric" or "float4" or "float8" &&
            System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?\z")) return value;
        if (name == "bool" && value is "true" or "false") return value;
        return value.Contains('\\') ? "E'" + value.Replace("\\", "\\\\").Replace("'", "\\'") + "'" : "'" + value.Replace("'", "''") + "'";
    }
    private static PgSqlParser.TypeName TextType() => new PostgreSqlQueryParser().Parse("SELECT NULL::pg_catalog.text").Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val.TypeCast.TypeName;
    private static string ExpressionSql(Node node)
    {
        var parsed = new PostgreSqlQueryParser().Parse("SELECT 1"); parsed.Stmts[0].Stmt.SelectStmt.TargetList[0].ResTarget.Val = node.Clone();
        return RoutineSqlPreparation.Deparse(parsed)[7..].Trim().TrimEnd(';');
    }
    private static async Task Execute(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction); await command.ExecuteNonQueryAsync(token);
    }
}
