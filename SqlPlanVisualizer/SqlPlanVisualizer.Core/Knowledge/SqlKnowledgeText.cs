using System.Text.RegularExpressions;

namespace SqlPlanVisualizer.Core.Knowledge;

public sealed record SqlKnowledgeTextPart(string Text, string? ArticleId = null);

public static partial class SqlKnowledgeText
{
    [GeneratedRegex(@"\[([^\[\]]+)\]\(concept:([a-z0-9_-]+)\)")]
    private static partial Regex LinkPattern();
    /// <summary>A concept: hivatkozásokat külön szövegrészekre bontja, hogy a WPF kattintható belső linket tudjon rajzolni.</summary>
    public static IEnumerable<SqlKnowledgeTextPart> Parse(string? text)
    {
        text ??= "";
        int offset = 0;
        foreach (Match match in LinkPattern().Matches(text))
        {
            if (match.Index > offset) yield return new(text[offset..match.Index]);
            yield return new(match.Groups[1].Value, match.Groups[2].Value);
            offset = match.Index + match.Length;
        }
        if (offset < text.Length) yield return new(text[offset..]);
    }
}
