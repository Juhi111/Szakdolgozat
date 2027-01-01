using System.Text.Json;

namespace SqlPlanVisualizer.Core.Knowledge;

/// <summary>Csak beágyazott, verziózott tananyag. Nincs adatbázis- vagy hálózati elérés.</summary>
public static class KnowledgeCatalog
{
    private static readonly Lazy<IReadOnlyList<KnowledgeArticle>> Content = new(Load);
    public static IReadOnlyList<KnowledgeArticle> Articles => Content.Value;
    public static KnowledgeArticle? ForRule(string? id) => Articles.FirstOrDefault(a => a.RuleIds.Contains(id, StringComparer.Ordinal));
    public static KnowledgeArticle? Find(string? id) => Articles.FirstOrDefault(a => a.Id == id);
    /// <summary>Minden keresőszót megkövetel a cikk szövegében; az ékezet- és kis/nagybetű-eltérést figyelmen kívül hagyja.</summary>
    public static IEnumerable<KnowledgeArticle> Search(string? query)
    {
        var words = KnowledgeSearch.Fold(query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return Articles.Where(a =>
        {
            var searchable = KnowledgeSearch.Fold(string.Join(" ", new[] { a.Title, a.Category, a.Summary }.Concat(a.Keywords)
                .Concat(a.Sections.Select(s => s.Title + " " + s.Text)).Concat(a.RuleIds)
                .Concat(a.Examples.Select(e => e.Title + " " + e.Sql + " " + e.Explanation))));
            return words.All(w => searchable.Contains(w, StringComparison.Ordinal));
        });
    }

    /// <summary>Beolvassa a beágyazott JSON-cikkeket, és még megjelenítés előtt ellenőrzi az azonosítókat, példákat és forrásokat.</summary>
    private static IReadOnlyList<KnowledgeArticle> Load()
    {
        var assembly = typeof(KnowledgeCatalog).Assembly;
        var list = new List<KnowledgeArticle>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.Contains(".Knowledge.Content.") && n.EndsWith(".json")).OrderBy(n => n))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var article = JsonSerializer.Deserialize<KnowledgeArticle>(stream) ?? throw new InvalidDataException(name);
            if (string.IsNullOrWhiteSpace(article.Id) || article.Examples.Length == 0 || article.Sources.Length == 0 ||
                !article.Examples.All(ValidExample) || !article.Inputs.Concat(article.Examples.Select(e => e.Result)).All(ValidTable) ||
                !article.Sources.All(ValidSource))
                throw new InvalidDataException($"Hiányos tudástári cikk: {name}");
            list.Add(article);
        }
        if (list.Count == 0 || list.Select(a => a.Id).Distinct().Count() != list.Count ||
            list.SelectMany(a => a.RuleIds).Distinct().Count() != list.Sum(a => a.RuleIds.Length))
            throw new InvalidDataException("Hiányzó vagy ismétlődő tudástári azonosítók.");
        return list.AsReadOnly();
    }

    /// <summary>A támogatott szemléltetési módhoz teljes, nem negatív mérési adatokat és értelmes példaszöveget vár.</summary>
    private static bool ValidExample(KnowledgeExample example) =>
        example.Visual is "table" or "timeline" or "estimate" or "plan" &&
        double.IsFinite(example.EstimatedRows) && example.EstimatedRows >= 0 &&
        double.IsFinite(example.ActualRows) && example.ActualRows >= 0 &&
        !string.IsNullOrWhiteSpace(example.Title) && !string.IsNullOrWhiteSpace(example.Sql) &&
        !string.IsNullOrWhiteSpace(example.Explanation) && !string.IsNullOrWhiteSpace(example.Change) &&
        example.Metrics.All(metric => !string.IsNullOrWhiteSpace(metric.Label) && double.IsFinite(metric.Value) && metric.Value >= 0) &&
        (example.Visual != "plan" || example.Metrics.Length > 0 &&
            !string.IsNullOrWhiteSpace(example.MetricTitle) && !string.IsNullOrWhiteSpace(example.MetricUnit));

    private static bool ValidTable(KnowledgeTable table) => table.Rows.All(row => row.Values.Length == table.Columns.Length);
    private static bool ValidSource(KnowledgeSource source) => Uri.TryCreate(source.Url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}
