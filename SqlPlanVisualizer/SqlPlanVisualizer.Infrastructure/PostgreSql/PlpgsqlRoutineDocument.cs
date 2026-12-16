using Google.Protobuf;
using System.Text;
using System.Text.Json;
using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public sealed record PlpgsqlVariable(string Name, string TypeName);
public sealed record PlpgsqlExpression(string Sql, int ParseMode, string Context);

/// <summary>Statikus SQL-utasítás a PL/pgSQL-törzsön belüli, ellenőrzött forráspozíciójával együtt.</summary>
public sealed class PlpgsqlSelectFragment
{
    private const int ReservedParameterStart = 1000000;
    private readonly Dictionary<int, Node> _bindings = [];
    internal PlpgsqlSelectFragment(int number, int start, int length, string originalText, string sql, string context,
        string? intoClause, IReadOnlyList<PlpgsqlVariable> variables, IReadOnlySet<string> qualifiers)
    {
        Number = number;
        Start = start;
        Length = length;
        OriginalText = originalText;
        Sql = sql;
        Context = context;
        IntoClause = intoClause;
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        var nodes = CollectNodes(parsed);
        var names = variables.Select(v => v.Name).ToHashSet(StringComparer.Ordinal);
        var bindingKeys = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (node.ParamRef is { Number: >= ReservedParameterStart })
                throw new InvalidOperationException("A rutin fenntartott paraméterszámot használ; ez a SELECT nem írható át automatikusan.");
            if (node.ColumnRef is not { } column || column.Fields.Any(f => f.String is null)) continue;
            string[] parts = column.Fields.Select(f => f.String.Sval).ToArray();
            bool variable = parts.Length > 0 && names.Contains(parts[0]) ||
                (parts.Length > 1 && qualifiers.Contains(parts[0]) && names.Contains(parts[1]));
            if (!variable) continue;
            string key = string.Join("\0", parts);
            if (!bindingKeys.TryGetValue(key, out int id))
            {
                id = ReservedParameterStart + _bindings.Count;
                bindingKeys.Add(key, id);
                _bindings.Add(id, node.Clone());
            }
            node.ParamRef = new() { Number = id };
        }
        RewriteSql = RoutineSqlPreparation.Deparse(parsed);
    }
    public int Number { get; internal set; }
    public int Start { get; }
    public int Length { get; }
    public string OriginalText { get; }
    public string Sql { get; }
    public string RewriteSql { get; }
    public string Context { get; }
    public string? IntoClause { get; }

    private IReadOnlyDictionary<int, int> InputBindings(ParseResult parsed, IReadOnlyList<RoutineInputParameter> parameters, string routineName)
    {
        var result = new Dictionary<int, int>();
        foreach (var binding in _bindings)
        {
            var parts = binding.Value.ColumnRef.Fields.Select(f => f.String.Sval).ToArray();
            string? name = parts.Length == 1 ? parts[0] : parts.Length == 2 && parts[0] == routineName ? parts[1] : null;
            for (int i = 0; i < parameters.Count; i++)
            {
                if (parameters[i].Name != name || parameters[i].Mode != "IN") continue;
                result.Add(binding.Key, i);
                break;
            }
        }
        new PostgreSqlAstWalker().Walk(parsed, 1, entry =>
        {
            if (entry.Node is ParamRef { Number: > 0 and < ReservedParameterStart } p && p.Number <= parameters.Count && parameters[p.Number - 1].Mode == "IN")
                result[p.Number] = p.Number - 1;
        });
        return result;
    }

    internal (string Sql, IReadOnlyDictionary<int, int> Bindings) PrepareWithParameters(IReadOnlyList<RoutineInputParameter> parameters, string routineName)
    {
        var parsed = new PostgreSqlQueryParser().Parse(RewriteSql);
        var bindings = InputBindings(parsed, parameters, routineName);
        var nodes = CollectNodes(parsed);
        foreach (var node in nodes)
            if (node.ParamRef is { } parameter && bindings.TryGetValue(parameter.Number, out int index) &&
                RoutineSelectPreparation.TryReadType(parameters[index].SqlType, out var type))
                node.TypeCast = new() { Arg = node.Clone(), TypeName = type };
        return (RoutineSqlPreparation.Deparse(parsed), bindings);
    }

    private static List<Node> CollectNodes(IMessage root)
    {
        var nodes = new List<Node>();
        new PostgreSqlAstWalker().Walk(root, 1, entry =>
        {
            if (entry.Node is Node node) nodes.Add(node);
        });
        return nodes;
    }

    internal IReadOnlyList<string> UnqualifiedInputs(IReadOnlyDictionary<int, int> bindings) => _bindings
        .Where(binding => bindings.ContainsKey(binding.Key) && binding.Value.ColumnRef.Fields.Count == 1)
        .Select(binding => binding.Value.ColumnRef.Fields[0].String.Sval).Distinct().ToArray();
    internal bool HasQualifiedInput(IReadOnlyDictionary<int, int> bindings) => _bindings
        .Any(binding => bindings.ContainsKey(binding.Key) && binding.Value.ColumnRef.Fields.Count > 1);

    public string RestoreBindings(string rewrittenSql)
    {
        var parsed = new PostgreSqlQueryParser().Parse(rewrittenSql);
        new ExplainQueryValidator().Validate(rewrittenSql);
        var nodes = CollectNodes(parsed);
        foreach (var node in nodes)
        {
            if (node.ParamRef is not { Number: >= ReservedParameterStart } parameter) continue;
            if (!_bindings.TryGetValue(parameter.Number, out var original))
                throw new InvalidOperationException("Ismeretlen helyi változóhivatkozás az átírt SELECT-ben.");
            node.ColumnRef = original.ColumnRef.Clone();
        }
        return RoutineSqlPreparation.Deparse(parsed);
    }

    internal string ReplacementText(string restoredSql)
    {
        string sql = restoredSql.Trim().TrimEnd(';');
        if (Context == "Perform")
        {
            var tokens = PlpgsqlNativeParser.Scan(sql);
            if (tokens.Count == 0 || !tokens[0].Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("A PERFORM átírásának SELECT-tel kell kezdődnie.");
            sql = "PERFORM" + sql[tokens[0].End..];
        }
        if (IntoClause is { Length: > 0 })
        {
            int depth = 0;
            var select = PlpgsqlNativeParser.Scan(sql).FirstOrDefault(token =>
            {
                if (token.Text == "(") depth++;
                else if (token.Text == ")") depth--;
                return depth == 0 && token.Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase);
            });
            if (select is null) throw new InvalidOperationException("Az INTO célváltozó helye nem állítható elő.");
            sql = sql.Insert(select.End, " " + IntoClause);
        }
        return sql;
    }
}

/// <summary>A PL/pgSQL valódi szintaxisfáját használja; a cserék nem érintik a szövegliterálokat és megjegyzéseket.</summary>
public sealed class PlpgsqlRoutineDocument
{
    private readonly int _bodyStart;
    private readonly string _delimiter;
    private PlpgsqlRoutineDocument(string definition, string body, int bodyStart, string delimiter, string tree,
        IReadOnlyList<PlpgsqlVariable> variables, IReadOnlyList<string> statements, IReadOnlyList<PlpgsqlExpression> expressions,
        IReadOnlyList<PlpgsqlSelectFragment> selects, IReadOnlyList<string> unsupported, IReadOnlyList<string> contextWarnings)
    {
        Definition = definition;
        Body = body;
        _bodyStart = bodyStart;
        _delimiter = delimiter;
        NativeTreeJson = tree;
        Variables = variables;
        Statements = statements;
        Expressions = expressions;
        Selects = selects;
        UnsupportedReasons = unsupported;
        ContextWarnings = contextWarnings;
    }
    public string Definition { get; }
    public string Body { get; }
    public string NativeTreeJson { get; }
    public IReadOnlyList<PlpgsqlVariable> Variables { get; }
    public IReadOnlyList<string> Statements { get; }
    public IReadOnlyList<PlpgsqlExpression> Expressions { get; }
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
        using var native = PlpgsqlNativeParser.Parse(definition);
        if (native.RootElement.GetArrayLength() != 1 || !native.RootElement[0].TryGetProperty("PLpgSQL_function", out var tree))
            throw new FormatException("A PL/pgSQL parser nem adott egyetlen rutint.");
        var variables = new List<PlpgsqlVariable>();
        if (tree.TryGetProperty("datums", out var datums))
            foreach (var datum in datums.EnumerateArray())
                foreach (var node in datum.EnumerateObject())
                    if (node.Value.TryGetProperty("refname", out var name) && name.GetString() is { } variable && !variable.StartsWith('('))
                    {
                        string type = node.Value.TryGetProperty("datatype", out var datatype) && datatype.TryGetProperty("PLpgSQL_type", out var typeNode) && typeNode.TryGetProperty("typname", out var typname)
                            ? typname.GetString() ?? "" : "record";
                        variables.Add(new(variable, type.Trim()));
                    }
        var statements = new List<string>();
        var expressions = new List<PlpgsqlExpression>();
        var candidates = new List<Candidate>();
        var expressionCandidates = new List<Candidate>();
        var qualifiers = new HashSet<string>(StringComparer.Ordinal) { function.Funcname.Last().String.Sval };
        var unsupported = new List<string>();
        var contextWarnings = new List<string>();
        bool hasDynamicSql = false;
        Visit(tree, "routine");
        if (hasDynamicSql) expressionCandidates.Clear();
        var tokens = PlpgsqlNativeParser.Scan(body);
        if (HasVariableConflictDirective(tokens))
        {
            unsupported.Add("A rutin egyéni változónév-feloldást használ; a SELECT-ek automatikus átírása kihagyva.");
            candidates.Clear();
            expressionCandidates.Clear();
            contextWarnings.Add("Az egyéni változónév-feloldás miatt a SELECT-ek önálló előkészítése nem támogatott.");
        }
        var occupied = new List<(int Start, int End)>();
        var fragments = new List<PlpgsqlSelectFragment>();
        var hosts = new List<Span>();
        foreach (var candidate in candidates)
        {
            try
            {
                var span = Locate(body, tokens, candidate, occupied);
                occupied.Add((span.Start, span.End));
                hosts.Add(span);
                string sql = candidate.Sql;
                string context = candidate.Context;
                int start = span.Start, end = span.End;
                var parsed = new PostgreSqlQueryParser().Parse(sql);
                if (parsed.Stmts.Count != 1) throw new InvalidOperationException("Nem egyetlen SQL-utasítás.");
                var stmt = parsed.Stmts[0].Stmt;
                if (stmt.InsertStmt is { SelectStmt.SelectStmt: not null } insert && insert.OnConflictClause is null && insert.ReturningList.Count == 0 && insert.WithClause is null && insert.SelectStmt.SelectStmt.ValuesLists.Count == 0)
                {
                    var sqlTokens = PlpgsqlNativeParser.Scan(sql);
                    int depth = 0;
                    var queryStart = sqlTokens.FirstOrDefault(t =>
                    {
                        if (t.Text == "(") depth++;
                        else if (t.Text == ")") depth--;
                        return depth == 0 && (t.Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase) || t.Text.Equals("WITH", StringComparison.OrdinalIgnoreCase));
                    });
                    if (queryStart is null) throw new InvalidOperationException("Az INSERT lekérdezésének helye nem határozható meg.");
                    sql = sql[queryStart.Start..];
                    start += queryStart.Start;
                    context = "InsertSelect";
                }
                else if (stmt.SelectStmt is null) continue;
                new ExplainQueryValidator().Validate(sql);
                fragments.Add(new(0, start, end - start, body[start..end], sql, context, span.Into, variables, qualifiers));
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
            {
                unsupported.Add($"{candidate.Line}. sor: {ex.Message}");
            }
        }
        // A skalár allekérdezés akkor is SQL marad, ha értékadás, IF-feltétel, RETURN-kifejezés,
        // UPDATE/DELETE-feltétel vagy INSERT VALUES-kifejezés része.
        foreach (var expression in expressionCandidates)
        {
            try
            {
                if (!ContainsParenthesizedSelect(expression.Sql)) continue;
                var span = Locate(body, tokens, expression, []);
                if (!hosts.Any(h => h.Start == span.Start && h.End == span.End)) hosts.Add(span);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
            {
                unsupported.Add($"{expression.Line}. sor: a beágyazott SELECT helye nem határozható meg. {ex.Message}");
            }
        }
        foreach (var host in hosts)
        {
            var nested = ParenthesizedSelects(body[host.Start..host.End]).OrderBy(s => s.Start).ThenByDescending(s => s.End - s.Start);
            foreach (var nestedSpan in nested)
            {
                int start = host.Start + nestedSpan.Start, end = host.Start + nestedSpan.End;
                if (fragments.Any(f => start < f.Start + f.Length && end > f.Start)) continue;
                string sql = body[start..end];
                try
                {
                    new ExplainQueryValidator().Validate(sql);
                    fragments.Add(new(0, start, end - start, sql, sql, "NestedQuery", null, variables, qualifiers));
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
                {
                    unsupported.Add($"A beágyazott SELECT nem írható át önállóan: {ex.Message}");
                }
            }
        }
        fragments = fragments.OrderBy(f => f.Start).ToList();
        for (int i = 0; i < fragments.Count; i++)
            fragments[i].Number = i + 1;
        return new(definition, body, bodyStart, delimiter, native.RootElement.GetRawText(), variables, statements, expressions, fragments, unsupported, contextWarnings.Distinct().ToArray());

        void Visit(JsonElement element, string context, int contextLine = 0, bool dynamicExpression = false)
        {
            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                    Visit(item, context, contextLine, dynamicExpression);
                return;
            }
            if (element.ValueKind != JsonValueKind.Object) return;
            foreach (var property in element.EnumerateObject())
            {
                string next = context;
                int nextLine = contextLine;
                bool nextDynamic = dynamicExpression || property.Name == "dynquery";
                if (property.Name == "PLpgSQL_var" && property.Value.TryGetProperty("lineno", out var declarationLine))
                    nextLine = declarationLine.GetInt32();
                if (property.Name.StartsWith("PLpgSQL_stmt_", StringComparison.Ordinal))
                {
                    next = property.Name;
                    statements.Add(next);
                    var statement = property.Value;
                    int line = statement.TryGetProperty("lineno", out var n) ? n.GetInt32() : 0;
                    nextLine = line;
                    if (statement.TryGetProperty("label", out var label) && label.GetString() is { } labelName) qualifiers.Add(labelName);
                    (string? field, string kind) = next switch
                    {
                        "PLpgSQL_stmt_return_query" => ("query", "ReturnQuery"),
                        "PLpgSQL_stmt_execsql" => ("sqlstmt", "Sql"),
                        "PLpgSQL_stmt_fors" => ("query", "ForQuery"),
                        "PLpgSQL_stmt_perform" => ("expr", "Perform"),
                        _ => (null, "")
                    };
                    if (field is not null && statement.TryGetProperty(field, out var expression) && expression.TryGetProperty("PLpgSQL_expr", out var expr) && expr.TryGetProperty("query", out var query))
                    {
                        bool hasInto = statement.TryGetProperty("into", out var into) && into.GetBoolean();
                        candidates.Add(new(query.GetString()!, hasInto ? "SelectInto" : kind, line, hasInto));
                    }
                    if (next is "PLpgSQL_stmt_dynexecute" or "PLpgSQL_stmt_dynfors" || next == "PLpgSQL_stmt_return_query" && statement.TryGetProperty("dynquery", out _))
                    {
                        hasDynamicSql = true;
                        unsupported.Add($"{line}. sor: a dinamikusan összeállított SQL kimarad az átírásból.");
                        contextWarnings.Add("A dinamikus SQL futás közben hozhat létre a SELECT-ekhez szükséges adatállapotot.");
                    }
                    if (next is "PLpgSQL_stmt_commit" or "PLpgSQL_stmt_rollback") contextWarnings.Add("A saját tranzakciókezelés hatása az önálló SELECT-mérésből hiányzik.");
                }
                if (property.Name == "PLpgSQL_expr" && property.Value.TryGetProperty("query", out var text))
                {
                    int parseMode = property.Value.TryGetProperty("parseMode", out var mode) ? mode.GetInt32() : 0;
                    expressions.Add(new(text.GetString()!, parseMode, context));
                    if (parseMode != 0 && contextLine > 0 && !dynamicExpression && !context.Contains("dyn", StringComparison.Ordinal))
                        expressionCandidates.Add(new(text.GetString()!, "Expression", contextLine, false));
                }
                Visit(property.Value, next, nextLine, nextDynamic);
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
        using var parsed = PlpgsqlNativeParser.Parse(definition);
        return definition;
    }

    private sealed record Candidate(string Sql, string Context, int Line, bool Into);
    private sealed record Span(int Start, int End, string? Into);
    private static Span Locate(string body, IReadOnlyList<PlpgsqlNativeParser.Token> tokens, Candidate candidate, IReadOnlyList<(int Start, int End)> occupied)
    {
        byte[] source = Encoding.UTF8.GetBytes(body), query = Encoding.UTF8.GetBytes(candidate.Sql);
        string first = PlpgsqlNativeParser.Scan(candidate.Sql).FirstOrDefault()?.Text ?? "";
        var matches = new List<Span>();
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (candidate.Context != "Expression" && (token.Line < candidate.Line || occupied.Any(s => token.Start >= s.Start && token.Start < s.End))) continue;
            bool perform = candidate.Context == "Perform";
            if (!token.Text.Equals(perform ? "PERFORM" : first, StringComparison.OrdinalIgnoreCase)) continue;
            if (candidate.Context == "ReturnQuery" && (i < 2 || !tokens[i - 1].Text.Equals("QUERY", StringComparison.OrdinalIgnoreCase) || !tokens[i - 2].Text.Equals("RETURN", StringComparison.OrdinalIgnoreCase) || tokens[i - 2].Line != candidate.Line)) continue;
            if (candidate.Context == "ForQuery" && (i < 1 || !tokens[i - 1].Text.Equals("IN", StringComparison.OrdinalIgnoreCase) ||
                !tokens.Take(i).Any(t => t.Line == candidate.Line && t.Text.Equals("FOR", StringComparison.OrdinalIgnoreCase)))) continue;
            int sourceStart = Encoding.UTF8.GetByteCount(body.AsSpan(0, token.Start));
            int byteLength = query.Length + (perform ? 1 : 0);
            if (sourceStart + byteLength > source.Length) continue;
            byte[] actual = source.AsSpan(sourceStart, byteLength).ToArray();
            if (perform) actual = Encoding.UTF8.GetBytes("SELECT" + Encoding.UTF8.GetString(actual)[7..]);
            int firstDifference = -1, lastDifference = -1;
            bool valid = true;
            for (int j = 0; j < query.Length; j++)
            {
                if (query[j] == actual[j]) continue;
                if (!candidate.Into || query[j] != (byte)' ')
                {
                    valid = false;
                    break;
                }
                if (firstDifference < 0) firstDifference = j;
                lastDifference = j;
            }
            if (!valid) continue;
            int end = token.Start + Encoding.UTF8.GetCharCount(source.AsSpan(sourceStart, byteLength));
            string? into = null;
            if (candidate.Into)
            {
                if (firstDifference < 0)
                {
                    // A lezáró INTO részt a natív elemző levágja a lekérdezésről, nem szóközökre cseréli.
                    var tail = tokens.Skip(i + 1).SkipWhile(t => t.Start < end).TakeWhile(t => t.Text != ";").ToArray();
                    if (tail.Length < 2 || !tail[0].Text.Equals("INTO", StringComparison.OrdinalIgnoreCase)) continue;
                    into = body[tail[0].Start..tail[^1].End];
                    end = tail[^1].End;
                }
                else
                {
                    into = Encoding.UTF8.GetString(actual.AsSpan(firstDifference, lastDifference - firstDifference + 1));
                    if (!into.StartsWith("INTO", StringComparison.OrdinalIgnoreCase)) continue;
                    // Az INTO és célja között a libpg_query által lecserélt minden bájtnak szóköznek kell lennie a lekérdezésben.
                    if (query.AsSpan(firstDifference, lastDifference - firstDifference + 1).ContainsAnyExcept((byte)' ')) continue;
                }
            }
            if (occupied.Any(s => token.Start < s.End && end > s.Start)) continue;
            matches.Add(new(token.Start, end, into));
        }
        // Az utasítások forrássorrendben következnek; az egy sorban ismétlődő azonos utasításokat egyenként használjuk fel.
        if (matches.Count == 0) throw new InvalidOperationException("Az SQL pontos helye nem azonosítható; az automatikus visszaillesztés kihagyva.");
        // A natív JSON-fában a deklarációk kifejezései megelőzik az utasítások törzsét. A sorpozíciók
        // vizsgálata előtt a teljes törzsben megszámoljuk a pontos egyezéseket; az ismétlődő skalár
        // kifejezések tulajdonosa nem határozható meg biztonságosan a bejárás sorrendjéből.
        if (candidate.Context == "Expression" && matches.Count > 1)
            throw new InvalidOperationException("A kifejezés többször szerepel a rutinban; a pontos helye nem egyértelmű, ezért változatlan maradt.");
        int firstLine = tokens.First(t => t.Start == matches[0].Start).Line;
        if (firstLine != candidate.Line && candidate.Context is not "ReturnQuery" and not "ForQuery")
        {
            int index = 0;
            while (tokens[index].Start != matches[0].Start) index++;
            bool expressionAfterKeyword = candidate.Context == "Expression" && FollowsExpressionKeyword(index);
            if (!expressionAfterKeyword) throw new InvalidOperationException("Az SQL sorpozíciója nem egyezik a PL/pgSQL fával.");
        }
        return matches[0];

        bool FollowsExpressionKeyword(int index) => index > 0 && tokens[index - 1].Line == candidate.Line &&
            new[] { "IF", "ELSIF", "WHILE", "RETURN", "WHEN", ":=", "=", "DEFAULT" }.Contains(tokens[index - 1].Text, StringComparer.OrdinalIgnoreCase);
    }

    private static bool ContainsParenthesizedSelect(string sql) => ParenthesizedSelects(sql).Count > 0;
    private static IReadOnlyList<Span> ParenthesizedSelects(string sql)
    {
        var tokens = PlpgsqlNativeParser.Scan(sql);
        var openings = new Stack<int>();
        var result = new List<Span>();
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text == "(") openings.Push(i);
            else if (tokens[i].Text == ")" && openings.TryPop(out int opening) && opening + 1 < i &&
                (tokens[opening + 1].Text.Equals("SELECT", StringComparison.OrdinalIgnoreCase) || tokens[opening + 1].Text.Equals("WITH", StringComparison.OrdinalIgnoreCase)))
                result.Add(new(tokens[opening + 1].Start, tokens[i - 1].End, null));
        }
        return result;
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
