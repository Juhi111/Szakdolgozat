using System.Globalization;
using System.Text.Json;
using System.Text;
namespace SqlPlanVisualizer.Core.Knowledge;

/// <summary>Csak beágyazott, verziózott tananyag. Nincs adatbázis- vagy hálózati elérés.</summary>
public static class KnowledgeCatalog
{
    private static readonly Lazy<IReadOnlyList<KnowledgeArticle>> Content = new(Load);
    public static IReadOnlyList<KnowledgeArticle> Articles => Content.Value;
    public static KnowledgeArticle? ForRule(string? id) => Articles.FirstOrDefault(a => a.RuleIds.Contains(id, StringComparer.Ordinal));
    public static KnowledgeArticle? Find(string? id) => Articles.FirstOrDefault(a => a.Id == id);
    public static IEnumerable<KnowledgeArticle> Search(string? query)
    {
        var words = Fold(query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return Articles.Where(a =>
        {
            var searchable = Fold(string.Join(" ", new[] { a.Title, a.Category, a.Summary }.Concat(a.Keywords)
                .Concat(a.Sections.Select(s => s.Title + " " + s.Text)).Concat(a.RuleIds)
                .Concat(a.Examples.Select(e => e.Title + " " + e.Sql + " " + e.Explanation))));
            return words.All(w => searchable.Contains(w, StringComparison.Ordinal));
        });
    }
    // A magyar ö/ő/ü/ű a nyelvi összehasonlításban külön betű. Az ékezetek eltávolítása
    // egységessé teszi az ékezet nélküli keresést Windows NLS és Linux ICU használatakor.
    private static string Fold(string value) => string.Concat(value.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant();

    private static IReadOnlyList<KnowledgeArticle> Load()
    {
        var assembly = typeof(KnowledgeCatalog).Assembly;
        var list = new List<KnowledgeArticle>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.Contains(".Knowledge.Content.") && n.EndsWith(".json")).OrderBy(n => n))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var article = JsonSerializer.Deserialize<KnowledgeArticle>(stream) ?? throw new InvalidDataException(name);
            if (string.IsNullOrWhiteSpace(article.Id) || article.Examples.Length == 0 || article.Sources.Length == 0 ||
                article.Examples.Any(e => e.Visual is not ("table" or "timeline" or "estimate" or "plan") || !double.IsFinite(e.EstimatedRows) || !double.IsFinite(e.ActualRows) || e.EstimatedRows < 0 || e.ActualRows < 0 ||
                    string.IsNullOrWhiteSpace(e.Title) || string.IsNullOrWhiteSpace(e.Sql) || string.IsNullOrWhiteSpace(e.Explanation) || string.IsNullOrWhiteSpace(e.Change) ||
                    e.Metrics.Any(m => string.IsNullOrWhiteSpace(m.Label) || !double.IsFinite(m.Value) || m.Value < 0) ||
                    e.Visual == "plan" && (e.Metrics.Length == 0 || string.IsNullOrWhiteSpace(e.MetricTitle) || string.IsNullOrWhiteSpace(e.MetricUnit))) ||
                article.Inputs.Concat(article.Examples.Select(e => e.Result)).Any(t => t.Rows.Any(row => row.Values.Length != t.Columns.Length)) ||
                article.Sources.Any(s => !Uri.TryCreate(s.Url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps))
                throw new InvalidDataException($"Hiányos tudástári cikk: {name}");
            list.Add(article);
        }
        if (list.Count == 0 || list.Select(a => a.Id).Distinct().Count() != list.Count ||
            list.SelectMany(a => a.RuleIds).Distinct().Count() != list.Sum(a => a.RuleIds.Length))
            throw new InvalidDataException("Hiányzó vagy ismétlődő tudástári azonosítók.");
        return list.AsReadOnly();
    }
}
