namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public sealed record SqlHighlightSpan(int Start, int Length);
public sealed record RoutineDefinitionDisplay(string Text, IReadOnlyList<SqlHighlightSpan> Changes);

/// <summary>Az előnézetben a teljes módosított SELECT-et jelöli, a rutin többi részét változatlanul hagyja.</summary>
public static class RoutineDefinitionHighlight
{
    private const int MaximumCharacters = 150_000;

    /// <summary>A formázott eredeti és javasolt definícióban teljes megváltozott SELECT-eket jelöl, túl nagy vagy bizonytalan forrásnál kiemelés nélkül.</summary>
    public static RoutineDefinitionDisplay Create(string? original, string? suggested)
    {
        original ??= ""; suggested ??= "";
        if (suggested.Length == 0) return new("", []);
        // Nagy szövegnél is a teljes definíció marad másolható, költséges feldolgozás nélkül.
        if (original.Length > MaximumCharacters || suggested.Length > MaximumCharacters) return new(suggested, []);
        var before = SqlDisplayFormatter.FormatRoutineDisplay(original);
        var after = SqlDisplayFormatter.FormatRoutineDisplay(suggested);
        if (before.Text.Length > MaximumCharacters || after.Text.Length > MaximumCharacters || before.Changes.Count != after.Changes.Count)
            return new(after.Text, []);
        try
        {
            var spans = after.Changes.Where((span, index) => !ComparisonTokens(Slice(before, before.Changes[index]))
                .SequenceEqual(ComparisonTokens(Slice(after, span)))).ToArray();
            return new(after.Text, spans);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            return new(after.Text, []);
        }
    }

    private static string Slice(RoutineDefinitionDisplay display, SqlHighlightSpan span) => display.Text.Substring(span.Start, span.Length);

    private static string[] ComparisonTokens(string sql) => PlpgsqlNativeParser.Scan(sql).Select(TokenKey).ToArray();
    /// <summary>Csak az idézetlen tokenek kis- és nagybetűit egységesíti; literálok és idézett nevek tartalma jelentést hordoz.</summary>
    private static string TokenKey(PlpgsqlNativeParser.Token token) =>
        token.Text.Contains('"') || token.Text.Contains('\'') || token.Text.StartsWith('$') ? token.Text : token.Text.ToUpperInvariant();
}
