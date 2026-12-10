using System.Globalization;
using System.Text.Json;
using System.Text;
using System.Security.Cryptography;
using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Visualization;

public sealed record NodeComparisonSelection(IReadOnlyList<PlanNode> Original, IReadOnlyList<PlanNode> Suggested, string Title, string Explanation, string Metrics);

/// <summary>Óvatos szerkezeti megfeleltetés; nem állítja, hogy ez okozta a futásidő csökkenését.</summary>
public static class PlanNodeComparison
{
    private static readonly string[] IdentityFields = ["Schema", "Alias", "Index Name", "Filter", "Index Cond", "Recheck Cond", "Join Filter", "Hash Cond", "Merge Cond", "Join Type", "Strategy", "Group Key", "Sort Key", "Output", "Subplan Name", "Parent Relationship", "CTE Name", "Function Name", "Parallel Aware"];
    private static string Property(PlanNode node, string key) => node.AdditionalProperties.TryGetValue(key, out var value) ? value.GetRawText() : "";
    private static string Signature(PlanNode node) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { node.NodeType, node.RelationName, Fields = IdentityFields.Select(k => Property(node, k)).ToArray(), Children = node.Children.Select(Signature).ToArray() }))));
    private static IEnumerable<PlanNode> Nodes(PlanNode root)
    {
        yield return root;
        foreach (var child in root.Children)
            foreach (var node in Nodes(child))
                yield return node;
    }
    private static bool SameRelation(PlanNode a, PlanNode b) => a.RelationName == b.RelationName && Property(a, "Schema") == Property(b, "Schema") && Property(a, "Alias") == Property(b, "Alias");
    private static string Number(double? value) => value is double n && double.IsFinite(n) && n >= 0 ? n.ToString("N3", CultureInfo.GetCultureInfo("hu-HU")) : "nincs adat";
    public static NodeComparisonSelection Compare(PlanNode original, PlanNode suggested, PlanNode selected, bool fromOriginal)
    {
        var source = Nodes(fromOriginal ? original : suggested).ToArray();
        var target = Nodes(fromOriginal ? suggested : original).ToArray();
        if (!source.Contains(selected))
            throw new ArgumentException("A kijelölt művelet nem tartozik a tervhez.", nameof(selected));
        string signature = Signature(selected);
        var matches = target.Where(n => Signature(n) == signature).ToArray();
        var sources = new[] { selected };
        string title, explanation;
        if (matches.Length == 1 && source.Count(n => Signature(n) == signature) == 1)
        {
            title = "Azonos szerkezetű művelet mindkét tervben";
            explanation = "A művelettípus, az elérhető azonosító mezők, a feltételek és a gyermekműveletek szerkezete megegyezik, és a megfelelés mindkét oldalon egyedi. Ez szerkezeti megfeleltetés, nem az SQL-ek eredményazonosságának bizonyítása.";
        }
        else
        {
            matches = target.Where(n => n.NodeType == selected.NodeType && SameRelation(n, selected)).ToArray();
            if (matches.Length == 0 && selected.RelationName is not null)
                matches = target.Where(n => SameRelation(n, selected)).ToArray();
            if (matches.Length == 0)
            {
                title = fromOriginal ? "Csak az eredeti tervben azonosítható művelet" : "Csak a javasolt tervben azonosítható művelet";
                explanation = "Nem találtunk kellően hasonló megfelelőt. A feladatot más műveletek is átvehették; ebből nem következik, hogy az elvégzett munka teljesen megszűnt vagy újonnan keletkezett.";
            }
            else
            {
                sources = source.Where(n => n.NodeType == selected.NodeType && SameRelation(n, selected)).ToArray();
                title = sources.Length > 1 || matches.Length > 1 ? "Hasonló műveletcsoportok — nincs egyedi párosítás" : "Lehetséges megfelelő — megváltozott szerkezet vagy feltételek";
                explanation = "A művelettípus vagy a hivatkozott tábla alapján találtunk hasonló műveleteket. A feltételek, az index és a gyermekműveletek eltérhetnek. A kiemelés vizsgálati segítség; nem bizonyítja, hogy ezek pontosan egymást váltották fel.";
            }
        }
        var before = fromOriginal ? sources : matches;
        var after = fromOriginal ? matches : sources;
        if (before.Length == 1 && after.Length == 1)
        {
            var a = before[0];
            var b = after[0];
            if (a.NodeType != b.NodeType)
                explanation += $" A tábla elérésének módja: {a.NodeType} → {b.NodeType}. {PlanOperatorGuide.Describe(b.NodeType)}";
            if (a.ActualLoops is > 0 && b.ActualLoops is >= 0 && a.ActualLoops != b.ActualLoops)
                explanation += b.ActualLoops == 0 ? " A javasolt tervben ez a művelet nem futott le." : b.ActualLoops < a.ActualLoops ? " A javasolt tervben kevesebbszer hajtották végre ezt a műveletet; ez kevesebb ismételt munkára utalhat." : " A javasolt tervben többször hajtották végre ezt a műveletet; az ismétlések költségét is érdemes megvizsgálni.";
            var changed = IdentityFields.Where(k => Property(a, k) != Property(b, k)).Select(k => k switch { "Filter" => "szűrés", "Index Cond" => "indexfeltétel", "Index Name" => "index", "Output" => "kimenet", "Group Key" => "csoportosítás", "Sort Key" => "rendezés", _ => k }).ToArray();
            if (changed.Length > 0)
                explanation += " Eltérő tervadatok: " + string.Join(", ", changed) + ".";
        }
        string Describe(string label, PlanNode[] nodes) => label + $" ({nodes.Length} művelet)\n" + (nodes.Length == 0 ? "Nincs azonosított megfelelő." : string.Join("\n", nodes.Select(n => $"{PlanStructureComparison.Key(n)} — végrehajtás: {Number(n.ActualLoops)}; sor/végrehajtás: {Number(n.ActualRows)}; idő/végrehajtás: {Number(n.ActualTotalTime)} ms")));
        return new(before, after, title, explanation, Describe("Eredeti", before) + "\n\n" + Describe("Javasolt", after) + "\n\nEzek a kiválasztott tervek egy-egy futásának adatai, nem csomópontonkénti mediánok. Az idők a gyermekműveleteket is tartalmazzák, ezért nem adhatók össze és nem tekinthetők a teljes gyorsulásból való részesedésnek. Hiányzó mérési adat nem jelent nullát.");
    }
}
