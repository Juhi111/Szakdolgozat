using System.Data;
using Npgsql;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Kis táblamintákból javasol tesztértékeket. Az eredeti SELECT-et és a rutint nem futtatja.</summary>
internal sealed class RoutineParameterSuggestionService
{
    private const int MaximumCandidateBranches = 288;
    private const string DefaultLimitValue = "10";
    private const int SampleTimeoutSeconds = 2;
    private const int SampleLockTimeoutSeconds = 1;
    private const int MaxSources = 12;
    private const int MaxNotices = 3;
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Rövid, korlátozott táblamintákból egy teljes tesztesetet keres; a teljes rutin-SELECT-et nem futtatja.</summary>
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
        var sources = changes.SelectMany(change => RoutineSampleQueryBuilder.FindSources(change, plan.Parameters))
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

    /// <summary>Az első típushelyes, teljes jelöltet adja vissza; ennek hiányában felsorolja a még hiányzó paramétereket.</summary>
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

    /// <summary>A kézi értékeket és literál alapértékeket veszi alapul; felismert LIMIT-paraméterhez kis próbalimitet választ.</summary>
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
                if (RoutineSampleQueryBuilder.TryParameter(scope.LimitCount, change.InputBindings, out int limit) &&
                    (seeds[limit] is null || !long.TryParse(seeds[limit], out long count) || count <= 0))
                    seeds[limit] = DefaultLimitValue; // Az ismert LIMIT kis pozitív próbaértéket kap; szűrési értéket nem találgatunk.
            }
        }
        return seeds;
    }

    // Lusta keresés: csak az első típushelyes teljes jelöltig járjuk be az alternatívákat.
    internal static IEnumerable<string?[]> Candidates(string?[] seeds, IReadOnlyList<IReadOnlyDictionary<int, string>> choices, HashSet<int> fixedIndexes)
    {
        var groups = choices.GroupBy(choice => string.Join(",", choice.Keys.Order()))
            .OrderByDescending(group => group.First().Count)
            .Select(group => group.DistinctBy(choice => string.Join("\0", choice.OrderBy(pair => pair.Key).Select(pair => pair.Key + ":" + pair.Value))).ToArray()).ToArray();
        int remaining = MaximumCandidateBranches;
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
    /// <summary>Az adatbázisból kapott szöveget típushoz illő, biztonságosan idézett SQL-literállá alakítja.</summary>
    private static string Literal(string value, string sqlType)
    {
        RoutineSelectPreparation.TryReadType(sqlType, out var type);
        string name = type.Names[^1].String.Sval;
        if (name is "int2" or "int4" or "int8" or "numeric" or "float4" or "float8" &&
            System.Text.RegularExpressions.Regex.IsMatch(value, @"\A[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?\z")) return value;
        if (name == "bool" && value is "true" or "false") return value;
        return value.Contains('\\') ? "E'" + value.Replace("\\", "\\\\").Replace("'", "\\'") + "'" : "'" + value.Replace("'", "''") + "'";
    }
    private static async Task Execute(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(token);
    }
}
