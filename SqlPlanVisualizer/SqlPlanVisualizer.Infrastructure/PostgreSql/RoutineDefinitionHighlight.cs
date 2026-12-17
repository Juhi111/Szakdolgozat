using PgSqlParser;
using PgSqlParser.Utils;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public sealed record SqlHighlightSpan(int Start, int Length);
public sealed record RoutineDefinitionDisplay(string Text, IReadOnlyList<SqlHighlightSpan> Changes);

/// <summary>Az előnézetben a teljes módosított SELECT-et jelöli, a rutin többi részét változatlanul hagyja.</summary>
public static class RoutineDefinitionHighlight
{
    private const int MaximumCharacters = 150_000;
    private sealed record Select(int Start, int Length, string[] Tokens);

    public static RoutineDefinitionDisplay Create(string? original, string? suggested)
    {
        original ??= ""; suggested ??= "";
        if (suggested.Length == 0) return new("", []);
        // Nagy szövegnél is a teljes definíció marad másolható, költséges feldolgozás nélkül.
        if (original.Length > MaximumCharacters || suggested.Length > MaximumCharacters) return new(suggested, []);
        string before = SqlDisplayFormatter.FormatRoutineDefinition(original);
        string after = SqlDisplayFormatter.FormatRoutineDefinition(suggested);
        if (before.Length > MaximumCharacters || after.Length > MaximumCharacters) return new(after, []);
        try
        {
            var left = Selects(before);
            var right = Selects(after);
            // Az átírás helyben cseréli a lekérdezéseket. Eltérő darabszámnál nem találgatjuk a megfeleltetést.
            if (left.Count != right.Count) return new(after, []);
            var spans = right.Where((query, index) => !query.Tokens.SequenceEqual(left[index].Tokens))
                .Select(query => new SqlHighlightSpan(query.Start, query.Length)).ToArray();
            return new(after, spans);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            return new(after, []);
        }
    }

    private static IReadOnlyList<Select> Selects(string definition)
    {
        var parsed = new PostgreSqlQueryParser().Parse(definition);
        var routine = parsed.Stmts.Single().Stmt.CreateFunctionStmt ?? throw new FormatException("Rutindefiníció szükséges.");
        var options = routine.Options.Select(node => node.DefElem).ToArray();
        string body = options.Single(option => option.Defname == "as").Arg.List.Items.Single().String.Sval;
        string language = options.Single(option => option.Defname == "language").Arg.String.Sval;
        int offset = BodyStart(definition, body);
        if (language == "plpgsql")
            return PlpgsqlRoutineDocument.Parse(definition).Selects.Select(query =>
                new Select(offset + query.Start, query.Length, ComparisonTokens(query.OriginalText))).ToArray();
        if (language != "sql") return [];

        var statements = new PostgreSqlQueryParser().Parse(body).Stmts;
        var offsets = new Utf8OffsetMapper(body);
        // Sok utasításnál a teljes definíció megmarad, de nem terheljük a felületet a tartományok összevetésével.
        if (statements.Count > 128) return [];
        var tokens = PlpgsqlNativeParser.Scan(body);
        var result = new List<Select>();
        foreach (var statement in statements)
        {
            if (statement.Stmt.SelectStmt is null) continue;
            int start = offsets.ToCharOffset(statement.StmtLocation);
            int length = statement.GetText(body, offsets).Length;
            var queryTokens = tokens.Where(token => token.Start >= start && token.End <= start + length && token.Text != ";").ToArray();
            if (queryTokens.Length == 0) continue;
            start = queryTokens[0].Start;
            int end = queryTokens[^1].End;
            result.Add(new(offset + start, end - start, queryTokens.Select(TokenKey).ToArray()));
        }
        return result;
    }

    private static int BodyStart(string definition, string body)
    {
        var tokens = PlpgsqlNativeParser.Scan(definition);
        for (int i = 1; i < tokens.Count; i++)
        {
            string text = tokens[i].Text;
            if (!tokens[i - 1].Text.Equals("AS", StringComparison.OrdinalIgnoreCase) || !text.StartsWith('$')) continue;
            int end = text.IndexOf('$', 1);
            if (end < 1) continue;
            string delimiter = text[..(end + 1)];
            if (text.Length == body.Length + 2 * delimiter.Length && text.EndsWith(delimiter, StringComparison.Ordinal) &&
                text.AsSpan(delimiter.Length, body.Length).SequenceEqual(body)) return tokens[i].Start + delimiter.Length;
        }
        throw new FormatException("A rutintörzs helye nem határozható meg.");
    }

    private static string[] ComparisonTokens(string sql) => PlpgsqlNativeParser.Scan(sql).Select(TokenKey).ToArray();
    private static string TokenKey(PlpgsqlNativeParser.Token token) =>
        token.Text.Contains('"') || token.Text.Contains('\'') || token.Text.StartsWith('$') ? token.Text : token.Text.ToUpperInvariant();
}
