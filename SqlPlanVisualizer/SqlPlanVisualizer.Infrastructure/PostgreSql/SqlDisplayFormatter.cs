using System.Text;
using System.Text.RegularExpressions;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Csak megjelenítési formázás; a végrehajtott SQL és a forrásazonosítók változatlanok.</summary>
public static class SqlDisplayFormatter
{
    private static readonly Regex Tokens = new("(?<dq>\\$(?:[A-Za-z_][A-Za-z0-9_]*)?\\$)[\\s\\S]*?\\k<dq>|'(?:''|\\\\.|[^'])*'|\"(?:\"\"|[^\"])*\"|[A-Za-z_][A-Za-z0-9_$]*|[^\\s]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    public static string Format(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
            return sql;
        try
        {
            string canonical = Canonical(sql);
            var tokens = Tokens.Matches(canonical).Cast<Match>().ToArray();
            var output = new StringBuilder();
            var queries = new HashSet<int>();
            var between = new HashSet<int>();
            int depth = 0, end = 0;
            for (int i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                string word = token.Value.ToUpperInvariant();
                string previous = i > 0 ? tokens[i - 1].Value.ToUpperInvariant() : "";
                bool closeQuery = word == ")" && queries.Contains(depth);
                if (word == ")")
                {
                    queries.Remove(depth);
                    between.Remove(depth);
                    depth = Math.Max(0, depth - 1);
                }
                if (word == "SELECT")
                    queries.Add(depth);
                bool clause = queries.Contains(depth) && word is "FROM" or "WHERE" or "HAVING" or "LIMIT" or "OFFSET" or "UNION" or "INTERSECT" or "EXCEPT" or "GROUP" or "ORDER" or "LEFT" or "RIGHT" or "FULL" or "INNER" or "CROSS" or "ON" or "WHEN" or "ELSE";
                if (word == "JOIN" && previous is not ("LEFT" or "RIGHT" or "FULL" or "INNER" or "CROSS" or "OUTER"))
                    clause = queries.Contains(depth);
                bool condition = word is "AND" or "OR";
                if (word == "BETWEEN")
                    between.Add(depth);
                if (word == "AND" && between.Remove(depth))
                    condition = false;
                bool newLine = i > 0 && (word == "SELECT" || clause || condition || closeQuery || (previous == "," && queries.Contains(depth)));
                if (newLine)
                {
                    output.AppendLine();
                    int indent = depth + (condition || previous == "," ? 1 : 0);
                    output.Append(' ', Math.Min(indent, 24) * 4);
                }
                else if (i > 0)
                    output.Append(canonical.AsSpan(end, token.Index - end));
                output.Append(token.Value);
                end = token.Index + token.Length;
                if (word == "(")
                    depth++;
            }
            string formatted = output.ToString();
            // Hibás tokenizálás vagy szóköz-módosítás esetén az eredeti szöveg marad.
            return Canonical(formatted) == canonical ? formatted : sql;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or RegexMatchTimeoutException) { return sql; }
    }

    /// <summary>A teljes definíció olvasható előnézete; a mentéshez továbbra is az eredeti szöveget használjuk.</summary>
    public static string FormatRoutineDefinition(string definition)
    {
        if (string.IsNullOrWhiteSpace(definition)) return definition;
        try
        {
            var parsed = new PostgreSqlQueryParser().Parse(definition);
            var routine = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.CreateFunctionStmt : null;
            if (routine is null) return definition;
            var options = routine.Options.Select(n => n.DefElem).ToArray();
            string language = options.FirstOrDefault(o => o.Defname == "language")?.Arg.String?.Sval ?? "";
            var bodyNode = options.FirstOrDefault(o => o.Defname == "as")?.Arg.List;
            if (language is not ("sql" or "plpgsql") || bodyNode?.Items.Count != 1 || bodyNode.Items[0].String is null)
                return definition;

            string body = bodyNode.Items[0].String.Sval;
            string displayBody = language == "sql" ? Format(body).Trim() : body;
            if (language == "sql" && Canonical(body) != Canonical(displayBody)) return definition;
            string delimiter = "$$";
            for (int i = 0; displayBody.Contains(delimiter, StringComparison.Ordinal); i++) delimiter = "$spv" + i + "$";
            string literal = delimiter + (language == "sql" ? Environment.NewLine + displayBody + Environment.NewLine : displayBody) + delimiter;

            string canonical = Canonical(definition);
            var tokens = Tokens.Matches(canonical).Cast<Match>().ToArray();
            var output = new StringBuilder();
            int depth = 0, end = 0;
            bool multilineList = false, expectBody = false;
            for (int i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                string word = token.Value.ToUpperInvariant();
                string previous = i > 0 ? tokens[i - 1].Value.ToUpperInvariant() : "";
                if (expectBody)
                {
                    output.Append(' ').Append(literal);
                    expectBody = false;
                }
                else
                {
                    bool newLine = i > 0 && depth == 0 && word is "RETURNS" or "LANGUAGE" or "AS" or "IMMUTABLE" or "STABLE" or "VOLATILE" or "STRICT" or "SECURITY" or "PARALLEL" or "COST" or "ROWS" or "SET" or "SUPPORT" or "WINDOW" or "LEAKPROOF" or "CALLED";
                    bool listLine = multilineList && depth == 1 && (previous is "(" or "," || word == ")");
                    if (newLine || listLine)
                    {
                        output.AppendLine();
                        if (listLine && word != ")") output.Append("    ");
                    }
                    else if (i > 0) output.Append(canonical.AsSpan(end, token.Index - end));
                    output.Append(token.Value);
                    if (word == "(" && depth++ == 0)
                    {
                        int nested = 1;
                        multilineList = false;
                        for (int j = i + 1; j < tokens.Length && nested > 0; j++)
                        {
                            string next = tokens[j].Value;
                            if (next == "(") nested++;
                            else if (next == ")") nested--;
                            else if (next == "," && nested == 1) multilineList = true;
                        }
                    }
                    else if (word == ")") { depth--; if (depth == 0) multilineList = false; }
                    if (depth == 0 && word == "AS") expectBody = true;
                }
                end = token.Index + token.Length;
            }
            string formatted = output.ToString();
            var verification = new PostgreSqlQueryParser().Parse(formatted);
            var displayRoutine = verification.Stmts.Single().Stmt.CreateFunctionStmt;
            var displayBodyNode = displayRoutine.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String;
            // A SQL-törzs külön lett ellenőrizve. A PL/pgSQL-törzs, a paraméterek és minden rutinopció változatlan.
            if (language == "plpgsql" && displayBodyNode.Sval != body) return definition;
            if (language == "sql" && Canonical(displayBodyNode.Sval) != Canonical(body)) return definition;
            displayBodyNode.Sval = body;
            return RoutineSqlPreparation.Deparse(verification) == canonical ? formatted : definition;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or RegexMatchTimeoutException) { return definition; }
    }

    private static string Canonical(string sql)
    {
        var result = Parser.Deparse(new PostgreSqlQueryParser().Parse(sql));
        if (result.Error is not null || result.Value is null)
            throw new FormatException("Az SQL nem formázható.");
        return result.Value;
    }
}
