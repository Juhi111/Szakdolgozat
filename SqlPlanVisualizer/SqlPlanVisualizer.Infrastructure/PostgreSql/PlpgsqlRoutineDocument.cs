using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public enum RoutineQueryContext { Unknown, Sql, ReturnQuery, SelectInto, ForQuery, Perform, InsertSelect, NestedQuery, Expression }

public sealed record PlpgsqlVariable(string Name, string TypeName);

/// <summary>A PL/pgSQL valódi szintaxisfáját használja; a cserék nem érintik a szövegliterálokat és megjegyzéseket.</summary>
public sealed class PlpgsqlRoutineDocument
{
    private readonly int _bodyStart;
    private readonly string _delimiter;
    private PlpgsqlRoutineDocument(string definition, string body, int bodyStart, string delimiter, PlpgsqlFunction function,
        IReadOnlyList<PlpgsqlVariable> variables, IReadOnlyList<PlpgsqlQuery> queries,
        IReadOnlyList<PlpgsqlSelectFragment> selects, IReadOnlyList<string> unsupported, IReadOnlyList<string> contextWarnings)
    {
        Definition = definition;
        Body = body;
        _bodyStart = bodyStart;
        _delimiter = delimiter;
        Function = function;
        Variables = variables;
        Queries = queries;
        Selects = selects;
        UnsupportedReasons = unsupported;
        ContextWarnings = contextWarnings;
    }
    public string Definition { get; }
    public string Body { get; }
    internal PlpgsqlFunction Function { get; }
    public IReadOnlyList<PlpgsqlVariable> Variables { get; }
    internal IReadOnlyList<PlpgsqlQuery> Queries { get; }
    public IReadOnlyList<PlpgsqlSelectFragment> Selects { get; }
    public IReadOnlyList<string> UnsupportedReasons { get; }
    public IReadOnlyList<string> ContextWarnings { get; }

    public static PlpgsqlRoutineDocument Parse(string definition)
    {
        var outer = new PostgreSqlQueryParser().Parse(definition);
        var function = outer.Stmts.Count == 1 ? outer.Stmts[0].Stmt.CreateFunctionStmt : null;
        if (function is null) throw new FormatException("Egyetlen rutindefiníció szükséges.");
        var options = function.Options.Select(n => n.DefElem).ToArray();
        if (options.FirstOrDefault(o => o.Defname == "language")?.Arg.String?.Sval != "plpgsql")
            throw new FormatException("A rutin nyelve nem PL/pgSQL.");
        var source = options.FirstOrDefault(o => o.Defname == "as")?.Arg.List;
        if (source?.Items.Count != 1 || source.Items[0].String is null)
            throw new FormatException("A rutin törzse nem egyetlen szövegliterál.");
        string body = source.Items[0].String.Sval;
        var outerTokens = PlpgsqlNativeParser.Scan(definition);
        var bodyTokens = outerTokens.Where(t => t.Text.StartsWith('$') && TryDollarBody(t.Text, out _, out var value) && value == body).ToArray();
        if (bodyTokens.Length != 1 || !TryDollarBody(bodyTokens[0].Text, out var delimiter, out _))
            throw new InvalidOperationException("A pontos visszaillesztéshez dolláridézetes rutintörzs szükséges. Töltsd be a rutin adatbázisból lekért definícióját.");
        int bodyStart = bodyTokens[0].Start + delimiter.Length;
        var native = PlpgsqlNativeParser.Parse(definition);
        var variables = native.Datums.Where(datum => datum.GetString("refname") is { } name && !name.StartsWith('('))
            .Select(datum => new PlpgsqlVariable(datum.GetString("refname")!,
                (datum.Children.FirstOrDefault(child => child.Kind == "PLpgSQL_type")?.GetString("typname") ?? "record").Trim())).ToArray();
        var queries = native.ParseQueries();
        var unsupported = new List<string>();
        var contextWarnings = new List<string>();
        var (candidates, expressionCandidates, qualifiers) = ReadCandidates(native.Root, function.Funcname.Last().String.Sval, unsupported, contextWarnings);
        var sourceText = new PlpgsqlSourceText(body);
        var tokens = sourceText.Tokens;
        if (HasVariableConflictDirective(tokens))
        {
            unsupported.Add("A rutin egyéni változónév-feloldást használ; a SELECT-ek automatikus átírása kihagyva.");
            candidates.Clear();
            expressionCandidates.Clear();
            contextWarnings.Add("Az egyéni változónév-feloldás miatt a SELECT-ek önálló előkészítése nem támogatott.");
        }
        var occupied = new List<(int Start, int End)>();
        var fragments = new List<PlpgsqlSelectFragment>();
        var hosts = new List<PlpgsqlSourceSpan>();
        foreach (var candidate in candidates)
        {
            try
            {
                var span = sourceText.Locate(candidate, occupied);
                occupied.Add((span.Start, span.End));
                hosts.Add(span);
                var fragment = ExtractSelect(body, candidate, span, variables, qualifiers);
                if (fragment is not null) fragments.Add(fragment);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
            {
                unsupported.Add($"{candidate.Line}. sor: {ex.Message}");
            }
        }
        AddExpressionHosts(sourceText, expressionCandidates, hosts, unsupported);
        AddNestedSelects(body, hosts, fragments, variables, qualifiers, unsupported);
        fragments = fragments.OrderBy(f => f.Start).ToList();
        for (int i = 0; i < fragments.Count; i++)
            fragments[i].Number = i + 1;
        return new(definition, body, bodyStart, delimiter, native, variables, queries, fragments, unsupported, contextWarnings.Distinct().ToArray());
    }

    private static (List<PlpgsqlQueryCandidate> Queries, List<PlpgsqlQueryCandidate> Expressions, HashSet<string> Qualifiers) ReadCandidates(
        PlpgsqlNode root, string routineName, List<string> unsupported, List<string> contextWarnings)
    {
        var candidates = new List<PlpgsqlQueryCandidate>();
        var expressionCandidates = new List<PlpgsqlQueryCandidate>();
        var qualifiers = new HashSet<string>(StringComparer.Ordinal) { routineName };
        bool hasDynamicSql = false;
        Visit(root, 0);
        if (hasDynamicSql) expressionCandidates.Clear();
        return (candidates, expressionCandidates, qualifiers);

        // A JSON-szerkezetet a parser bontja fel; itt csak a visszaillesztéshez szükséges sor és utasításkörnyezet öröklődik.
        void Visit(PlpgsqlNode node, int contextLine)
        {
            int line = node.LineNo ?? contextLine;
            if (node.GetString("label") is { } label) qualifiers.Add(label);
            (string? field, RoutineQueryContext kind) = node.Kind switch
            {
                "PLpgSQL_stmt_return_query" => ("query", RoutineQueryContext.ReturnQuery),
                "PLpgSQL_stmt_execsql" => ("sqlstmt", RoutineQueryContext.Sql),
                "PLpgSQL_stmt_fors" => ("query", RoutineQueryContext.ForQuery),
                "PLpgSQL_stmt_perform" => ("expr", RoutineQueryContext.Perform),
                _ => (null, RoutineQueryContext.Unknown)
            };
            if (field is not null && node.Json.TryGetProperty(field, out var expression))
            {
                var query = node.Children.First(child => child.Kind == "PLpgSQL_expr" &&
                    child.Json.Equals(expression.GetProperty("PLpgSQL_expr")));
                bool into = node.Json.TryGetProperty("into", out var value) && value.GetBoolean();
                candidates.Add(new(query.GetString("query")!, into ? RoutineQueryContext.SelectInto : kind, line, into));
            }
            if (node.Kind is "PLpgSQL_stmt_dynexecute" or "PLpgSQL_stmt_dynfors" ||
                node.Kind == "PLpgSQL_stmt_return_query" && node.Json.TryGetProperty("dynquery", out _))
            {
                hasDynamicSql = true;
                unsupported.Add($"{line}. sor: a dinamikusan összeállított SQL kimarad az átírásból.");
                contextWarnings.Add("A dinamikus SQL futás közben hozhat létre a SELECT-ekhez szükséges adatállapotot.");
            }
            if (node.Kind is "PLpgSQL_stmt_commit" or "PLpgSQL_stmt_rollback")
                contextWarnings.Add("A saját tranzakciókezelés hatása az önálló SELECT-mérésből hiányzik.");
            if (node.Kind == "PLpgSQL_expr" && node.Json.TryGetProperty("parseMode", out var mode) && mode.GetInt32() != 0 && line > 0)
                expressionCandidates.Add(new(node.GetString("query")!, RoutineQueryContext.Expression, line, false));
            foreach (var child in node.Children) Visit(child, line);
        }
    }

    private static PlpgsqlSelectFragment? ExtractSelect(string body, PlpgsqlQueryCandidate candidate, PlpgsqlSourceSpan span,
        IReadOnlyList<PlpgsqlVariable> variables, IReadOnlySet<string> qualifiers)
    {
        string sql = candidate.Sql;
        RoutineQueryContext context = candidate.Context;
        int start = span.Start, end = span.End;
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        if (parsed.Stmts.Count != 1) throw new InvalidOperationException("Nem egyetlen SQL-utasítás.");
        var stmt = parsed.Stmts[0].Stmt;
        if (stmt.InsertStmt is { } insert)
        {
            if (insert.SelectStmt?.SelectStmt is not { } query) return null;
            if (insert.OnConflictClause is not null || insert.ReturningClause is not null || insert.WithClause is not null)
                return null;
            if (query.ValuesLists.Count > 0) return null;

            int depth = 0;
            PlpgsqlNativeParser.Token? queryStart = null;
            foreach (var token in PlpgsqlNativeParser.Scan(sql))
            {
                if (token.Text == "(") depth++;
                else if (token.Text == ")") depth--;
                if (depth == 0 && (token.Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase) || token.Text.Equals("WITH", StringComparison.OrdinalIgnoreCase)))
                {
                    queryStart = token;
                    break;
                }
            }
            if (queryStart is null) throw new InvalidOperationException("Az INSERT lekérdezésének helye nem határozható meg.");
            sql = sql[queryStart.Start..];
            start += queryStart.Start;
            context = RoutineQueryContext.InsertSelect;
        }
        else if (stmt.SelectStmt is null) return null;
        new ExplainQueryValidator().Validate(sql);
        return new(0, start, end - start, body[start..end], sql, context, span.Into, variables, qualifiers);
    }

    private static void AddExpressionHosts(PlpgsqlSourceText sourceText, IReadOnlyList<PlpgsqlQueryCandidate> expressionCandidates,
        List<PlpgsqlSourceSpan> hosts, List<string> unsupported)
    {
        // A skalár allekérdezés akkor is SQL marad, ha értékadás, IF-feltétel, RETURN-kifejezés,
        // UPDATE/DELETE-feltétel vagy INSERT VALUES-kifejezés része.
        foreach (var expression in expressionCandidates)
        {
            try
            {
                if (PlpgsqlSourceText.ParenthesizedSelects(expression.Sql).Count == 0) continue;
                var span = sourceText.Locate(expression, []);
                if (!hosts.Any(h => h.Start == span.Start && h.End == span.End)) hosts.Add(span);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
            {
                unsupported.Add($"{expression.Line}. sor: a beágyazott SELECT helye nem határozható meg. {ex.Message}");
            }
        }
    }

    private static void AddNestedSelects(string body, IReadOnlyList<PlpgsqlSourceSpan> hosts, List<PlpgsqlSelectFragment> fragments,
        IReadOnlyList<PlpgsqlVariable> variables, IReadOnlySet<string> qualifiers, List<string> unsupported)
    {
        foreach (var host in hosts)
        {
            var nested = PlpgsqlSourceText.ParenthesizedSelects(body[host.Start..host.End]).OrderBy(s => s.Start).ThenByDescending(s => s.End - s.Start);
            foreach (var nestedSpan in nested)
            {
                int start = host.Start + nestedSpan.Start, end = host.Start + nestedSpan.End;
                if (fragments.Any(f => start < f.Start + f.Length && end > f.Start)) continue;
                string sql = body[start..end];
                try
                {
                    new ExplainQueryValidator().Validate(sql);
                    fragments.Add(new(0, start, end - start, sql, sql, RoutineQueryContext.NestedQuery, null, variables, qualifiers));
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
                {
                    unsupported.Add($"A beágyazott SELECT nem írható át önállóan: {ex.Message}");
                }
            }
        }
    }

    private static bool HasVariableConflictDirective(IReadOnlyList<PlpgsqlNativeParser.Token> tokens)
    {
        for (int i = 0; i + 1 < tokens.Count; i++)
            if (tokens[i].Text == "#" && tokens[i + 1].Text.Equals("variable_conflict", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public string BuildReplacement(IReadOnlyDictionary<int, string> rewrittenSelects)
        => BuildRestoredReplacement(rewrittenSelects.ToDictionary(change => change.Key, change =>
            (Selects.FirstOrDefault(fragment => fragment.Number == change.Key)
                ?? throw new ArgumentException("Ismeretlen SELECT szerepel a módosításban.")).RestoreBindings(change.Value)));

    // A planner már visszaállította a változóhivatkozásokat; ugyanazt az SQL-t illesztjük be, amelyet megjelenít.
    internal string BuildRestoredReplacement(IReadOnlyDictionary<int, string> restoredSelects)
    {
        if (restoredSelects.Keys.Any(number => Selects.All(s => s.Number != number)))
            throw new ArgumentException("Ismeretlen SELECT szerepel a módosításban.");
        string changed = Body;
        foreach (var fragment in Selects.Where(f => restoredSelects.ContainsKey(f.Number)).OrderByDescending(f => f.Start))
        {
            if (changed.Substring(fragment.Start, fragment.Length) != fragment.OriginalText)
                throw new InvalidOperationException("A SELECT forrása megváltozott; készíts új elemzést.");
            string replacement = fragment.ReplacementText(restoredSelects[fragment.Number]);
            if (replacement.Contains(_delimiter, StringComparison.Ordinal))
                throw new InvalidOperationException("Az átírt SQL ütközik a rutintörzs idézőjelével.");
            changed = changed.Remove(fragment.Start, fragment.Length).Insert(fragment.Start, replacement);
        }
        string definition = Definition.Remove(_bodyStart, Body.Length).Insert(_bodyStart, changed);
        _ = PlpgsqlNativeParser.Parse(definition);
        return definition;
    }

    private static bool TryDollarBody(string text, out string delimiter, out string body)
    {
        delimiter = body = "";
        if (!text.StartsWith('$')) return false;
        int end = text.IndexOf('$', 1);
        if (end < 1) return false;
        delimiter = text[..(end + 1)];
        if (text.Length < delimiter.Length * 2 || !text.EndsWith(delimiter, StringComparison.Ordinal)) return false;
        body = text.Substring(delimiter.Length, text.Length - delimiter.Length * 2);
        return true;
    }
}
