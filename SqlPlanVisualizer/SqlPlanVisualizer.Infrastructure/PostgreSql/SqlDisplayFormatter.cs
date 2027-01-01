using System.Text;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Csak megjelenítési formázás; a végrehajtott SQL és a forrásazonosítók változatlanok.</summary>
public static class SqlDisplayFormatter
{
    /// <summary>Olvasható SQL-t készít kommentekkel együtt; AST-eltérés vagy formázási hiba esetén megtartja a bemenetet.</summary>
    public static string Format(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql)) return sql;
        try
        {
            var parser = new PostgreSqlQueryParser();
            var original = parser.Parse(sql);
            // A rutinfejléc idézőjelezési javítása és a PL/pgSQL-törzs kezelése a rutinformázó feladata.
            if (original.Stmts.Any(statement => statement.Stmt.CreateFunctionStmt is not null))
                return FormatRoutineDefinition(sql);
            if (original.Stmts.Count == 0) return sql;
            // A 2.1-es Format minden újrahíváskor üres sort adhat a záró megjegyzés elé.
            // A megjegyzések térközét rögzítjük, a szövegük változatlan.
            var comments = PostgreSqlQueryParser.Read(() => Parser.DeparseComments(sql))
                .Select(comment => comment with { NewlinesBeforeComment = 1, NewlinesAfterComment = 1 }).ToArray();
            string formatted = PostgreSqlQueryParser.Read(() => Parser.Deparse(original,
                new DeparseOptions { PrettyPrint = true, Comments = comments })).Trim();
            return original.EqualsIgnoringLocations(parser.Parse(formatted)) ? formatted : sql;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { return sql; }
    }

    /// <summary>A teljes definíció olvasható előnézete; a mentéshez továbbra is az eredeti szöveget használjuk.</summary>
    public static string FormatRoutineDefinition(string definition) => FormatRoutineDisplay(definition).Text;

    /// <summary>A fejlécet és a törzset külön formázza, és az új szöveghez igazítja a kiemelhető SELECT-tartományokat.</summary>
    internal static RoutineDefinitionDisplay FormatRoutineDisplay(string definition)
    {
        if (string.IsNullOrWhiteSpace(definition)) return new(definition, []);
        try
        {
            var parsed = new PostgreSqlQueryParser().Parse(definition);
            var routine = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.CreateFunctionStmt : null;
            if (routine is null) return new(definition, []);
            var options = routine.Options.Select(n => n.DefElem).ToArray();
            string language = options.FirstOrDefault(o => o.Defname == "language")?.Arg.String?.Sval ?? "";
            var bodyNode = options.FirstOrDefault(o => o.Defname == "as")?.Arg.List;
            if (language is not ("sql" or "plpgsql") || bodyNode?.Items.Count != 1 || bodyNode.Items[0].String is null)
                return new(definition, []);

            string body = bodyNode.Items[0].String.Sval;
            var bodyDisplay = language == "sql" ? FormatSqlBody(body) : FormatPlpgsqlBody(definition, body);
            string displayBody = bodyDisplay.Text;
            if (language == "sql" && Canonical(body) != Canonical(displayBody)) return new(definition, []);
            string canonical = Canonical(definition);
            var (formatted, bodyOffset) = FormatRoutineHeader(canonical, displayBody, language);
            if (!IsEquivalentRoutine(canonical, formatted, body, language)) return new(definition, []);
            return new(formatted, bodyDisplay.Changes.Select(span => span with { Start = span.Start + bodyOffset }).ToArray());
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { return new(definition, []); }
    }

    /// <summary>A rutin fejlécét és paraméterlistáját tördeli, majd egyedi dollar-határolóval illeszti vissza a törzset.</summary>
    private static (string Text, int BodyOffset) FormatRoutineHeader(string canonical, string displayBody, string language)
    {
        string delimiter = "$$";
        for (int i = 0; displayBody.Contains(delimiter, StringComparison.Ordinal); i++) delimiter = "$spv" + i + "$";
        string literal = delimiter + (language == "sql" ? Environment.NewLine + displayBody + Environment.NewLine : displayBody) + delimiter;
        var tokens = PlpgsqlNativeParser.Scan(canonical);
        var output = new StringBuilder();
        int depth = 0, end = 0, bodyOffset = 0;
        bool multilineList = false, expectBody = false;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            string word = token.Text.ToUpperInvariant();
            string previous = i > 0 ? tokens[i - 1].Text.ToUpperInvariant() : "";
            if (expectBody)
            {
                bodyOffset = output.Length + 1 + delimiter.Length + (language == "sql" ? Environment.NewLine.Length : 0);
                output.Append(' ').Append(literal);
                expectBody = false;
            }
            else
            {
                bool startsHeaderClause = i > 0 && depth == 0 && word is
                    "RETURNS" or "LANGUAGE" or "AS" or "IMMUTABLE" or "STABLE" or "VOLATILE" or "STRICT" or "SECURITY" or
                    "PARALLEL" or "COST" or "ROWS" or "SET" or "SUPPORT" or "WINDOW" or "LEAKPROOF" or "CALLED";
                bool startsListLine = multilineList && depth == 1 && (previous is "(" or "," || word == ")");
                if (startsHeaderClause || startsListLine)
                {
                    output.AppendLine();
                    if (startsListLine && word != ")") output.Append("    ");
                }
                else if (i > 0) output.Append(canonical.AsSpan(end, token.Start - end));
                output.Append(token.Text);
                if (word == "(")
                {
                    if (depth == 0) multilineList = HasTopLevelComma(tokens, i);
                    depth++;
                }
                else if (word == ")")
                {
                    depth--;
                    if (depth == 0) multilineList = false;
                }
                if (depth == 0 && word == "AS") expectBody = true;
            }
            end = token.End;
        }
        return (output.ToString(), bodyOffset);
    }

    /// <summary>A paraméterlistában keres vesszőt a beágyazott típus- vagy kifejezés-zárójelek figyelmen kívül hagyásával.</summary>
    private static bool HasTopLevelComma(IReadOnlyList<PlpgsqlNativeParser.Token> tokens, int openingIndex)
    {
        int depth = 1;
        for (int i = openingIndex + 1; i < tokens.Count && depth > 0; i++)
        {
            string word = tokens[i].Text;
            if (word == "(") depth++;
            else if (word == ")") depth--;
            else if (word == "," && depth == 1) return true;
        }
        return false;
    }

    /// <summary>A formázott fejléc AST-jét, illetve a törzs SQL-szerkezetét vagy PL/pgSQL-tokenjeit veti össze az eredetivel.</summary>
    private static bool IsEquivalentRoutine(string canonical, string formatted, string originalBody, string language)
    {
        var verification = new PostgreSqlQueryParser().Parse(formatted);
        var routine = verification.Stmts.Single().Stmt.CreateFunctionStmt;
        var bodyNode = routine.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String;
        // A törzs formázását külön ellenőrizzük, majd az eredeti törzzsel az összes rutinopciót is összevetjük.
        if (language == "plpgsql" && !SameTokens(originalBody, bodyNode.Sval)) return false;
        if (language == "sql" && Canonical(bodyNode.Sval) != Canonical(originalBody)) return false;
        bodyNode.Sval = originalBody;
        return RoutineSqlPreparation.Deparse(verification) == canonical;
    }

    /// <summary>Az SQL-törzset formázza, és összegyűjti a benne található SELECT-ek új karaktertartományait.</summary>
    private static RoutineDefinitionDisplay FormatSqlBody(string body)
    {
        string text = Format(body).Trim();
        var spans = SqlStatementRanges.Read(text).Where(range => range.Statement.Stmt.SelectStmt is not null)
            .Select(range => new SqlHighlightSpan(range.Start, range.Length)).ToArray();
        return new(text, spans.Length <= 128 ? spans : []);
    }

    /// <summary>Csak a kiemelt SQL-részek tördelését módosítja, majd tokenegyezéssel védi a PL/pgSQL-törzs tartalmát.</summary>
    private static RoutineDefinitionDisplay FormatPlpgsqlBody(string definition, string body)
    {
        var document = PlpgsqlRoutineDocument.Parse(definition);
        var output = new StringBuilder();
        var spans = new List<SqlHighlightSpan>();
        int end = 0;
        foreach (var fragment in document.Selects.OrderBy(fragment => fragment.Start))
        {
            int lineStart = body.LastIndexOf('\n', Math.Max(0, fragment.Start - 1)) + 1;
            int indent = 0;
            while (lineStart + indent < fragment.Start && body[lineStart + indent] == ' ') indent++;
            string query = FormatFragment(fragment.OriginalText, indent);
            output.Append(body.AsSpan(end, fragment.Start - end));
            spans.Add(new(output.Length, query.Length));
            output.Append(query);
            end = fragment.Start + fragment.Length;
        }
        output.Append(body.AsSpan(end));
        string formatted = output.ToString();
        return SameTokens(body, formatted) ? new(formatted, spans) : new(body, []);
    }

    /// <summary>A lekérdezés tokenjeit behúzásokkal és tagmondatonkénti sortörésekkel rendezi; a BETWEEN belső AND-jét együtt tartja.</summary>
    private static string FormatFragment(string sql, int indent)
    {
        var tokens = PlpgsqlNativeParser.Scan(sql);
        var output = new StringBuilder();
        var queryDepths = new HashSet<int>();
        var betweenDepths = new HashSet<int>();
        int depth = 0, end = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            string word = token.Text.ToUpperInvariant();
            string previous = i > 0 ? tokens[i - 1].Text.ToUpperInvariant() : "";
            bool closesQuery = word == ")" && queryDepths.Contains(depth);
            if (word == ")")
            {
                queryDepths.Remove(depth);
                betweenDepths.Remove(depth);
                depth = Math.Max(0, depth - 1);
            }
            if (word is "SELECT" or "PERFORM") queryDepths.Add(depth);

            bool startsClause = queryDepths.Contains(depth) && word is
                "FROM" or "WHERE" or "HAVING" or "LIMIT" or "OFFSET" or "UNION" or "INTERSECT" or "EXCEPT" or
                "GROUP" or "ORDER" or "LEFT" or "RIGHT" or "FULL" or "INNER" or "CROSS" or "ON";
            if (word == "JOIN" && previous is not ("LEFT" or "RIGHT" or "FULL" or "INNER" or "CROSS" or "OUTER"))
                startsClause = queryDepths.Contains(depth);
            bool startsCondition = word is "AND" or "OR";
            if (word == "BETWEEN") betweenDepths.Add(depth);
            if (word == "AND" && betweenDepths.Contains(depth))
            {
                betweenDepths.Remove(depth);
                startsCondition = false;
            }

            bool continuesList = previous == "," && queryDepths.Contains(depth);
            bool startsLine = word == "SELECT" || startsClause || startsCondition || closesQuery || continuesList;
            string gap = sql[end..token.Start];
            if (i > 0 && string.IsNullOrWhiteSpace(gap) && startsLine)
            {
                int continuationIndent = startsCondition || previous == "," ? 1 : 0;
                int indentation = indent + Math.Min(depth + continuationIndent, 24) * 4;
                output.AppendLine().Append(' ', indentation);
            }
            else output.Append(gap);
            output.Append(token.Text);
            end = token.End;
            if (word == "(") depth++;
        }
        output.Append(sql.AsSpan(end));
        return output.ToString();
    }

    /// <summary>A szóközöktől független tokenegyezés védi a rutin formázás közbeni jelentését.</summary>
    private static bool SameTokens(string original, string formatted) =>
        PlpgsqlNativeParser.Scan(original).Select(token => token.Text).SequenceEqual(PlpgsqlNativeParser.Scan(formatted).Select(token => token.Text));

    /// <summary>Parse–deparse ciklussal ad összehasonlítható SQL-alakot, rutinfejlécnél a névidézési javítással.</summary>
    private static string Canonical(string sql)
        => RoutineSqlPreparation.Deparse(new PostgreSqlQueryParser().Parse(sql));
}
