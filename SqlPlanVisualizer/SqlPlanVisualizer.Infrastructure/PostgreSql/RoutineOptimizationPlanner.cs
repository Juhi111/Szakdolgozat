using System.Runtime.CompilerServices;
using System.Collections.ObjectModel;
using PgSqlParser;
using PgSqlParser.Utils;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az egyedi és a tömeges rutinmunkamenet közös, adatbázist nem futtató előkészítője.</summary>
public sealed class RoutineOptimizationPlanner
{
    private readonly SqlRewriteService _rewrite;
    // Csak a változatlan forrás szerkezetét őrizzük meg; metaadat és mentési jogosultság nem kerül a cache-be.
    private readonly ConditionalWeakTable<RoutineSource, Lazy<PreparedRoutine>> _documents = new();
    public RoutineOptimizationPlanner(SqlRewriteService? rewrite = null) => _rewrite = rewrite ?? new(SqlRewriteRuleFactory.CreateDefault());

    /// <summary>A rutin forrásából kiemeli az önálló SELECT-eket, majd elkészíti az átírásokat és a visszaillesztett definíciót.</summary>
    public RoutineOptimizationPlan Prepare(RoutineSource source, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return Rewrite(Extract(source), token);
    }

    // A kiemelt SELECT-eket a metaadatlekérés és az átírás ugyanabból az előkészítésből kapja.
    internal sealed record PreparedSelect(PlpgsqlSelectFragment Fragment, string Sql,
        IReadOnlyDictionary<int, int> Bindings);
    internal sealed record PreparedRoutine(RoutineOptimizationPlan Plan, IReadOnlyList<PreparedSelect> Queries,
        RoutineSelectContext? Context, Func<IReadOnlyDictionary<int, string>, string>? BuildReplacement);

    /// <summary>Azonos, változatlan forrásobjektum feldolgozását gyorsítótárazza; adatbázis-ellenőrzést és mentési jogosultságot nem tárol.</summary>
    internal PreparedRoutine Extract(RoutineSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return _documents.GetValue(source, key => new(() => ExtractCore(key))).Value;
    }

    /// <summary>Feldolgozza a fejlécet és a törzset, összerendeli a paramétereket, és összegyűjti a nem támogatott esetek okát.</summary>
    private static PreparedRoutine ExtractCore(RoutineSource source)
    {
        var notices = new List<string>();
        string language = "";
        IReadOnlyList<RoutineInputParameter> parameters = [];
        try
        {
            var parsed = new PostgreSqlQueryParser().Parse(source.Definition);
            var routine = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.CreateFunctionStmt : null;
            if (routine is null) throw new InvalidOperationException("Egyetlen függvény- vagy eljárásdefiníció szükséges.");
            ValidateIdentity(source.Routine, routine);
            var options = routine.Options.Select(n => n.DefElem).ToArray();
            language = options.FirstOrDefault(o => o.Defname == "language")?.Arg.String?.Sval ?? "";
            parameters = ReadParameters(routine);
            if (language is not ("sql" or "plpgsql"))
                throw new InvalidOperationException($"A(z) {language} nyelvű rutin még nem támogatott.");
            if (options.Any(o => o.Defname is "security" or "set"))
                throw new InvalidOperationException("A saját jogosultsági vagy munkamenet-beállítású rutint külön kell ellenőrizni.");
            IReadOnlyList<PlpgsqlSelectFragment> fragments;
            Func<IReadOnlyDictionary<int, string>, string> replace;
            RoutineSelectContext context;
            if (language == "plpgsql")
            {
                var document = PlpgsqlRoutineDocument.Parse(source.Definition);
                fragments = document.Selects;
                notices.AddRange(document.UnsupportedReasons);
                context = RoutineSelectContext.FromPlpgsql(document);
                replace = document.BuildRestoredReplacement;
            }
            else (fragments, context, replace) = ExtractSqlBody(source, parsed, parameters, notices);

            var prepared = new List<PreparedSelect>();
            foreach (var fragment in fragments)
            {
                var (symbolic, bindings) = fragment.PrepareWithParameters(parameters, source.Routine.Name);
                prepared.Add(new(fragment, symbolic, new ReadOnlyDictionary<int, int>(bindings.ToDictionary(pair => pair.Key, pair => pair.Value))));
            }
            var plan = new RoutineOptimizationPlan(source, language, Array.AsReadOnly(parameters.ToArray()), [], source.Definition,
                notices.Distinct().ToArray(), false, "");
            return new(plan, prepared.AsReadOnly(), context, replace);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            notices.Add(ex.Message);
            return new(new(source, language, parameters, [], source.Definition, notices.Distinct().ToArray(), false, ex.Message), [], null, null);
        }
    }

    /// <summary>SQL nyelvű rutinban az utasítások forrástartományát és a biztonságosan mérhető SELECT-eket keresi meg.</summary>
    private static (IReadOnlyList<PlpgsqlSelectFragment> Fragments, RoutineSelectContext Context, Func<IReadOnlyDictionary<int, string>, string> Replace) ExtractSqlBody(
        RoutineSource source, ParseResult parsed, IReadOnlyList<RoutineInputParameter> parameters, List<string> notices)
    {
        var bodyNode = parsed.Stmts[0].Stmt.CreateFunctionStmt.Options.FirstOrDefault(n => n.DefElem.Defname == "as")?.DefElem.Arg.List;
        if (bodyNode?.Items.Count != 1 || bodyNode.Items[0].String is null)
            throw new InvalidOperationException("A rutintörzs nem egyetlen szövegliterál.");
        string body = bodyNode.Items[0].String.Sval;
        var statements = new PostgreSqlQueryParser().Parse(body);
        var context = RoutineSelectContext.FromSql(statements);
        var queries = new List<PlpgsqlSelectFragment>();
        var variableNames = parameters.Select(p => p.Name).ToArray();
        foreach (var range in SqlStatementRanges.Read(body, statements))
        {
            if (range.Statement.Stmt.SelectStmt is null)
            {
                notices.Add("A SQL-nyelvű rutin nem SELECT utasítása változatlan maradt.");
                continue;
            }
            int start = range.Start, end = start + range.Length;
            string sql = body[start..end];
            try
            {
                new ExplainQueryValidator().Validate(sql);
                queries.Add(new(queries.Count + 1, start, end - start, sql, sql, RoutineQueryContext.Sql, null, variableNames,
                    new HashSet<string>(StringComparer.Ordinal) { source.Routine.Name }));
            }
            catch (ArgumentException ex) { notices.Add(ex.Message); }
        }
        return (queries, context, changes => BuildSqlReplacement(parsed, body, queries, changes));
    }

    /// <summary>A törzsben hátulról cseréli a kijelölt SQL-részeket, majd újraparszolva ellenőrzi az összerakott definíciót.</summary>
    private static string BuildSqlReplacement(ParseResult parsed, string body, IReadOnlyList<PlpgsqlSelectFragment> queries,
        IReadOnlyDictionary<int, string> changes)
    {
        string rewritten = body;
        foreach (var fragment in queries.Where(f => changes.ContainsKey(f.Number)).OrderByDescending(f => f.Start))
            rewritten = rewritten[..fragment.Start] + changes[fragment.Number].Trim().TrimEnd(';') + rewritten[(fragment.Start + fragment.Length)..];
        _ = new PostgreSqlQueryParser().Parse(rewritten);
        var result = parsed.Clone();
        result.Stmts[0].Stmt.CreateFunctionStmt.Replace = true;
        result.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval = rewritten;
        return RoutineSqlPreparation.Deparse(result);
    }

    /// <summary>Minden kiemelt SELECT-hez javaslatot és tesztelhetőségi indoklást készít; a teljes definícióba csak a kijelölt részeket írja vissza.</summary>
    internal RoutineOptimizationPlan Rewrite(PreparedRoutine prepared, CancellationToken token = default)
    {
        var plan = prepared.Plan;
        if (prepared.Context is not { } context || prepared.BuildReplacement is null) return plan;
        var notices = plan.Notices.ToList();
        try
        {
            var edits = new Dictionary<int, string>();
            var changes = new List<RoutineSqlChange>();
            // A teszteset minden bemeneti paraméterét ellenőrizzük, a SELECT-ben nem használtakat is.
            var unsupportedInput = plan.Parameters.FirstOrDefault(parameter => !RoutineSelectPreparation.TryReadType(parameter.SqlType, out _));
            foreach (var query in prepared.Queries)
            {
                token.ThrowIfCancellationRequested();
                var suggestion = _rewrite.SuggestCombined(query.Sql, token);
                if (suggestion is null) continue;
                var fragment = query.Fragment;
                string sql = fragment.RestoreBindings(suggestion.SuggestedSql);
                edits.Add(fragment.Number, sql);
                var unqualified = fragment.UnqualifiedInputs(query.Bindings);
                string block = unsupportedInput is not null
                    ? $"A(z) {unsupportedInput.Name} paraméter típusa még nem támogatott az önálló SELECT-méréshez."
                    : RoutineSelectPreparation.BindingBlockReason(query.Sql, query.Bindings);
                if (block.Length == 0) block = RoutineSelectPreparation.ProjectionConflictReason(fragment.Sql, unqualified,
                    fragment.HasQualifiedInput(query.Bindings) ? plan.Source.Routine.Name : null);
                if (block.Length == 0) block = context.BlockReason(query.Sql, query.Bindings, plan.Parameters);
                if (block.Length == 0)
                {
                    try
                    {
                        RoutineSelectSafetyGuard.ValidateSyntax(query.Sql);
                        RoutineSelectSafetyGuard.ValidateSyntax(suggestion.SuggestedSql);
                    }
                    catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { block = ex.Message; }
                }
                changes.Add(new(fragment.Number, ContextName(fragment.Context), fragment.Sql, sql, suggestion)
                {
                    CanTest = block.Length == 0,
                    TestBlockReason = block,
                    InputBindings = query.Bindings,
                    UnqualifiedInputNames = unqualified
                });
            }
            string replacement = changes.Count == 0 ? plan.Source.Definition : prepared.BuildReplacement(edits);
            if (changes.Count == 0) notices.Add("A jelenlegi szabályok nem találtak automatikusan átírható SELECT-et ebben a rutinban.");
            return plan with
            {
                Changes = changes.AsReadOnly(),
                ReplacementDefinition = replacement,
                Notices = notices.Distinct().ToArray(),
                CanTest = changes.Any(change => change.CanTest),
                TestBlockReason = string.Join(" ", changes.Where(change => !change.CanTest).Select(change => change.TestBlockReason).Distinct())
            };
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            return plan with { Notices = notices.Append(ex.Message).Distinct().ToArray(), TestBlockReason = ex.Message };
        }
    }

    /// <summary>A tárolandó definíciót saját újragenerálással veti össze, így tetszőleges rutinmódosítás nem csúszhat a kérésbe.</summary>
    public static void ValidateUpdate(RoutineUpdateRequest update)
    {
        var expected = new RoutineOptimizationPlanner().Prepare(new(update.Routine, update.OriginalDefinition));
        if (!expected.HasChanges || expected.ReplacementDefinition != update.ReplacementDefinition)
            throw new InvalidOperationException("A módosítás nem állítható elő újra az eredeti rutinból. Készíts új elemzést.");
    }

    /// <summary>A szerver a fejlécet normalizálhatja; a név, típus, paraméterek és teljes törzs egyezését AST-ként ellenőrizzük.</summary>
    public static bool DefinitionsMatch(string actual, string expected)
    {
        var left = new PostgreSqlQueryParser().Parse(actual);
        var right = new PostgreSqlQueryParser().Parse(expected);
        if (left.Stmts.Count != 1 || right.Stmts.Count != 1) return false;
        var a = left.Stmts[0].Stmt.CreateFunctionStmt;
        var b = right.Stmts[0].Stmt.CreateFunctionStmt;
        if (a is null || b is null || a.IsProcedure != b.IsProcedure) return false;
        a.Replace = b.Replace = true;
        return RoutineSqlPreparation.Deparse(left) == RoutineSqlPreparation.Deparse(right);
    }

    /// <summary>A bemeneti paramétereket olvassa ki deklarációs sorrendben; az OUT mezőket kihagyja, a VARIADIC bemenetet elutasítja.</summary>
    private static IReadOnlyList<RoutineInputParameter> ReadParameters(CreateFunctionStmt function)
    {
        var result = new List<RoutineInputParameter>();
        foreach (var node in function.Parameters)
        {
            var parameter = node.FunctionParameter;
            if (parameter.Mode is FunctionParameterMode.FuncParamOut or FunctionParameterMode.FuncParamTable) continue;
            if (parameter.Mode == FunctionParameterMode.FuncParamVariadic)
                throw new InvalidOperationException("A változó számú paraméterrel hívható rutin tesztje még nem támogatott.");
            result.Add(new(parameter.Name.Length > 0 ? parameter.Name : "$" + (result.Count + 1), parameter.ArgType.Deparse().GetValueOrThrow(),
                parameter.Mode == FunctionParameterMode.FuncParamInout ? "INOUT" : "IN"));
        }
        return result.AsReadOnly();
    }
    /// <summary>Ellenőrzi, hogy a forrás valóban a kiválasztott séma, rutinnév és függvény/eljárás típus definíciója.</summary>
    private static void ValidateIdentity(DatabaseRoutine routine, CreateFunctionStmt function)
    {
        if (function.Funcname.Count != 2 || function.Funcname[0].String.Sval != routine.Schema || function.Funcname[1].String.Sval != routine.Name ||
            (function.IsProcedure ? "p" : "f") != routine.Kind)
            throw new InvalidOperationException("A definíció nem a kiválasztott rutinhoz tartozik.");
    }
    private static string ContextName(RoutineQueryContext context) => context switch
    {
        RoutineQueryContext.ReturnQuery => "Visszaadott lekérdezés",
        RoutineQueryContext.SelectInto => "Változóba olvasott lekérdezés",
        RoutineQueryContext.ForQuery => "Ciklus lekérdezése",
        RoutineQueryContext.Perform => "PERFORM",
        RoutineQueryContext.InsertSelect => "INSERT forrása",
        RoutineQueryContext.NestedQuery => "Beágyazott lekérdezés",
        _ => "SELECT"
    };
}
