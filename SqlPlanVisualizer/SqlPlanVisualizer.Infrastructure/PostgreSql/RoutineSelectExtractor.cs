using System.Text;
using System.Text.RegularExpressions;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public sealed record ExtractedRoutineSelect(int Number, RoutineSqlPreparation Preparation);
public sealed record RoutineSelectExtraction(IReadOnlyList<ExtractedRoutineSelect> Selects, string? SkipReason);

/// <summary>Csak önálló SELECT-eket emel ki; soha nem hajtja végre a rutint.</summary>
public static class RoutineSelectExtractor
{
    public static RoutineSelectExtraction Extract(string definition)
    {
        try
        {
            var parsed = new PostgreSqlQueryParser().Parse(definition);
            var function = parsed.Stmts.Count == 1 ? parsed.Stmts[0].Stmt.CreateFunctionStmt : null;
            if (function is null) return Skip("Nem egyetlen függvény- vagy eljárásdefiníció.");
            var options = function.Options.Select(n => n.DefElem).ToArray();
            if (options.Any(o => o.Defname is "security" or "set"))
                return Skip("A saját jogosultsági vagy munkamenet-beállítású rutint külön kell előkészíteni.");
            var source = options.FirstOrDefault(o => o.Defname == "as")?.Arg.List;
            if (source?.Items.Count != 1 || source.Items[0].String is null)
                return Skip("Ez a rutintörzs nem emelhető ki automatikusan.");
            string language = options.FirstOrDefault(o => o.Defname == "language")?.Arg.String?.Sval ?? "";
            string body = source.Items[0].String.Sval;
            IEnumerable<string> queries;
            if (language == "sql")
            {
                var statements = new PostgreSqlQueryParser().Parse(body);
                // Egy korábbi írás eredményétől függő SELECT külön futtatva más adatot olvashatna.
                if (statements.Stmts.Any(s => s.Stmt.SelectStmt is null))
                    return Skip("A törzs nem csak SELECT-eket tartalmaz; a végrehajtási sorrend és az adatváltozás külön ellenőrzést igényel.");
                queries = statements.Stmts.Select(s =>
                {
                    var single = new ParseResult { Version = statements.Version };
                    single.Stmts.Add(s.Clone());
                    return RoutineSqlPreparation.Deparse(single);
                }).ToArray();
            }
            else if (language == "plpgsql")
            {
                var statements = SplitPlpgsql(body);
                if (statements.Count < 2 || !Regex.IsMatch(statements[0], @"^BEGIN\b", RegexOptions.IgnoreCase) ||
                    !Regex.IsMatch(statements[^1], @"^END$", RegexOptions.IgnoreCase))
                    return Skip("PL/pgSQL esetén csak helyi változó és vezérlési szerkezet nélküli BEGIN … RETURN QUERY SELECT … END törzs vehető át.");
                statements[0] = Regex.Replace(statements[0], @"^BEGIN\b", "", RegexOptions.IgnoreCase).Trim();
                var result = new List<string>();
                foreach (string statement in statements.Take(statements.Count - 1))
                {
                    if (Regex.IsMatch(statement, @"^RETURN$", RegexOptions.IgnoreCase)) continue;
                    var match = Regex.Match(statement, @"^RETURN\s+QUERY\s+(SELECT\b|WITH\b)", RegexOptions.IgnoreCase);
                    if (!match.Success)
                        return Skip("A PL/pgSQL törzs helyi állapotot, vezérlést vagy más műveletet tartalmaz. A SELECT-et külön kell előkészíteni; dinamikus SQL-t nem futtatunk.");
                    result.Add(statement[match.Groups[1].Index..]);
                }
                queries = result;
            }
            else return Skip($"A(z) {language} nyelvű rutin automatikus SELECT-kiemelése nem támogatott.");

            var selects = queries.Select((sql, index) => new ExtractedRoutineSelect(index + 1, RoutineSqlPreparation.FromSelect(function, sql))).ToArray();
            return selects.Length == 0 ? Skip("Nincs önállóan elemezhető SELECT a törzsben.") : new(selects, null);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            return Skip(ex.Message);
        }
    }

    private static RoutineSelectExtraction Skip(string reason) => new([], reason);

    // A pontosvessző csak SQL-szövegen, azonosítón, dolláridézeten és megjegyzésen kívül választ el.
    private static List<string> SplitPlpgsql(string text)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        for (int i = 0; i < text.Length;)
        {
            if (i + 1 < text.Length && text[i] == '-' && text[i + 1] == '-')
            {
                while (i < text.Length && text[i] != '\n') i++;
                current.Append(' '); continue;
            }
            if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '*')
            {
                int depth = 1; i += 2;
                while (i < text.Length && depth > 0)
                {
                    if (i + 1 < text.Length && text[i] == '/' && text[i + 1] == '*') { depth++; i += 2; }
                    else if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '/') { depth--; i += 2; }
                    else i++;
                }
                if (depth != 0) throw new FormatException("Lezáratlan megjegyzés a törzsben.");
                current.Append(' '); continue;
            }
            if (text[i] is '\'' or '"')
            {
                char quote = text[i]; int start = i++;
                bool escaped = quote == '\'' && start > 0 && text[start - 1] is 'E' or 'e' &&
                    (start < 2 || !char.IsLetterOrDigit(text[start - 2]) && text[start - 2] != '_');
                bool closed = false;
                while (i < text.Length)
                {
                    if (escaped && text[i] == '\\') { i += Math.Min(2, text.Length - i); continue; }
                    if (text[i++] != quote) continue;
                    if (i < text.Length && text[i] == quote) { i++; continue; }
                    closed = true; break;
                }
                if (!closed) throw new FormatException("Lezáratlan idézet a törzsben.");
                current.Append(text[start..i]); continue;
            }
            if (text[i] == '$')
            {
                var tag = Regex.Match(text[i..], @"^\$(?:[a-zA-Z_][a-zA-Z_0-9]*)?\$").Value;
                if (tag.Length > 0)
                {
                    int end = text.IndexOf(tag, i + tag.Length, StringComparison.Ordinal);
                    if (end < 0) throw new FormatException("Lezáratlan dolláridézet a törzsben.");
                    end += tag.Length; current.Append(text[i..end]); i = end; continue;
                }
            }
            if (text[i] == ';')
            {
                if (current.ToString().Trim() is { Length: > 0 } statement) result.Add(statement);
                current.Clear(); i++; continue;
            }
            current.Append(text[i++]);
        }
        if (current.ToString().Trim() is { Length: > 0 } last) result.Add(last);
        return result;
    }
}
