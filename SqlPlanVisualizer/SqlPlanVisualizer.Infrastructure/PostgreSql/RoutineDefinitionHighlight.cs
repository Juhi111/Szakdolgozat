namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public sealed record SqlHighlightSpan(int Start, int Length);
public sealed record RoutineDefinitionDisplay(string Text, IReadOnlyList<SqlHighlightSpan> Changes);

/// <summary>Az előnézetben a javasolt tokenek eltéréseit jelöli, a szóközök és sortörések változását nem.</summary>
public static class RoutineDefinitionHighlight
{
    private const int MaximumCharacters = 150_000;
    private const int MaximumCells = 100_000;
    private sealed record Token(int Start, int End, string Key);

    public static RoutineDefinitionDisplay Create(string? original, string? suggested)
    {
        original ??= ""; suggested ??= "";
        if (suggested.Length == 0) return new("", []);
        // Nagy szövegnél is a teljes definíció marad másolható, költséges összehasonlítás nélkül.
        if (original.Length > MaximumCharacters || suggested.Length > MaximumCharacters) return new(suggested, []);
        string before = SqlDisplayFormatter.FormatRoutineDefinition(original);
        string after = SqlDisplayFormatter.FormatRoutineDefinition(suggested);
        if (before.Length > MaximumCharacters || after.Length > MaximumCharacters) return new(after, []);
        try
        {
            var left = Scan(before);
            var right = Scan(after);
            var unchanged = new bool[right.Count];
            var matches = Enumerable.Repeat(-1, right.Count).ToArray();
            var removalContext = new bool[right.Count];
            Align(0, left.Count, 0, right.Count, 0);
            int previousLeft = -1, previousRight = -1;
            for (int i = 0; i <= right.Count; i++)
            {
                int match = i == right.Count ? left.Count : matches[i];
                if (match < 0) continue;
                // Tisztán törlő átírásnál (például DISTINCT elhagyása) a megmaradt környezetet jelöljük.
                if (match > previousLeft + 1 && i == previousRight + 1 && right.Count > 0)
                    removalContext[previousRight >= 0 ? previousRight : Math.Min(i, right.Count - 1)] = true;
                previousLeft = match;
                previousRight = i;
            }
            var spans = new List<SqlHighlightSpan>();
            for (int i = 0; i < right.Count; i++)
            {
                if (!Changed(i)) continue;
                int start = right[i].Start, end = right[i].End;
                while (i + 1 < right.Count && Changed(i + 1) && string.IsNullOrWhiteSpace(after[end..right[i + 1].Start])) end = right[++i].End;
                spans.Add(new(start, end - start));
            }
            return new(after, spans.AsReadOnly());

            bool Changed(int index) => !unchanged[index] || removalContext[index];
            void Match(int oldIndex, int newIndex) { unchanged[newIndex] = true; matches[newIndex] = oldIndex; }

            void Align(int a, int b, int c, int d, int depth)
            {
                while (a < b && c < d && left[a].Key == right[c].Key) Match(a++, c++);
                while (a < b && c < d && left[b - 1].Key == right[d - 1].Key) Match(--b, --d);
                if (a == b || c == d) return;
                if ((long)(b - a + 1) * (d - c + 1) <= MaximumCells)
                {
                    var lengths = new int[b - a + 1, d - c + 1];
                    for (int i = b - a - 1; i >= 0; i--)
                        for (int j = d - c - 1; j >= 0; j--)
                            lengths[i, j] = left[a + i].Key == right[c + j].Key ? 1 + lengths[i + 1, j + 1] : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
                    int x = 0, y = 0;
                    while (x < b - a && y < d - c)
                        if (left[a + x].Key == right[c + y].Key) { Match(a + x, c + y); x++; y++; }
                        else if (lengths[x + 1, y] >= lengths[x, y + 1]) x++;
                        else y++;
                    return;
                }
                if (depth >= 24) return;
                // Nagy tartományban csak az egyedi, sorrendben megmaradt tokenek körül bontunk tovább.
                var uniqueLeft = Enumerable.Range(a, b - a).GroupBy(i => left[i].Key).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
                var uniqueRight = Enumerable.Range(c, d - c).GroupBy(i => right[i].Key).Where(g => g.Count() == 1).Select(g => g.Single());
                var candidates = uniqueRight.Where(i => uniqueLeft.ContainsKey(right[i].Key)).Order().Select(i => (A: uniqueLeft[right[i].Key], B: i)).ToArray();
                var tails = new List<int>();
                var previous = new int[candidates.Length];
                for (int i = 0; i < candidates.Length; i++)
                {
                    int low = 0, high = tails.Count;
                    while (low < high) { int middle = (low + high) / 2; if (candidates[tails[middle]].A < candidates[i].A) low = middle + 1; else high = middle; }
                    previous[i] = low == 0 ? -1 : tails[low - 1];
                    if (low == tails.Count) tails.Add(i); else tails[low] = i;
                }
                if (tails.Count == 0) return;
                var anchors = new Stack<(int A, int B)>();
                for (int i = tails[^1]; i >= 0; i = previous[i]) anchors.Push(candidates[i]);
                foreach (var anchor in anchors)
                {
                    Align(a, anchor.A, c, anchor.B, depth + 1);
                    Match(anchor.A, anchor.B);
                    a = anchor.A + 1; c = anchor.B + 1;
                }
                Align(a, b, c, d, depth + 1);
            }
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
        {
            return new(after, []);
        }
    }

    private static IReadOnlyList<Token> Scan(string sql)
    {
        var result = new List<Token>();
        var tokens = PlpgsqlNativeParser.Scan(sql);
        bool body = false;
        foreach (var token in tokens)
        {
            if (body && token.Text.StartsWith('$') && token.Text.IndexOf('$', 1) is var end && end > 0)
            {
                string delimiter = token.Text[..(end + 1)];
                if (token.Text.EndsWith(delimiter, StringComparison.Ordinal) && token.Text.Length >= delimiter.Length * 2)
                {
                    string content = token.Text.Substring(delimiter.Length, token.Text.Length - delimiter.Length * 2);
                    result.Add(new(token.Start, token.Start + delimiter.Length, "$body$"));
                    foreach (var inner in PlpgsqlNativeParser.Scan(content)) Add(inner, token.Start + delimiter.Length);
                    result.Add(new(token.End - delimiter.Length, token.End, "$body$"));
                    body = false;
                    continue;
                }
            }
            Add(token, 0);
            body = token.Text.Equals("AS", StringComparison.OrdinalIgnoreCase);
        }
        return result;

        void Add(PlpgsqlNativeParser.Token token, int offset)
        {
            string text = token.Text;
            bool quoted = text.Contains('"') || text.Contains('\'') || text.StartsWith('$');
            result.Add(new(token.Start + offset, token.End + offset, quoted ? text : text.ToUpperInvariant()));
        }
    }
}
