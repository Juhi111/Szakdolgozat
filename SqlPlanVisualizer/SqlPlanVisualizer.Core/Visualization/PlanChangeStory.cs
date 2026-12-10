using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Visualization;

/// <summary>A megfigyelt végrehajtási módokat csoportosítja, csomópontegyezés vagy a gyorsulás okának állítása nélkül.</summary>
public sealed record PlanChangeStory(string Title, string Before, string After, string Explanation,
    IReadOnlyList<PlanNode> OriginalNodes, IReadOnlyList<PlanNode> SuggestedNodes)
{
    public string Benefit
    {
        get
        {
            bool Had(string type) => OriginalNodes.Any(n => n.NodeType == type);
            bool Has(string type) => SuggestedNodes.Any(n => n.NodeType == type);
            if (Had("Seq Scan") && Has("Bitmap Heap Scan"))
                return "Az index megmutatja, hol lehetnek találatok, majd a program együtt olvassa be az érintett adatlapokat. Nagy táblán, kevés találatnál ezzel sok felesleges olvasás maradhat el.";
            if (Had("Seq Scan") && (Has("Index Scan") || Has("Index Only Scan")))
                return "A teljes tábla átolvasása helyett az index segít megtalálni a keresett sorokat. Ez főleg akkor hasznos, ha a tábla nagy, de kevés sorra van szükség.";
            if (SuggestedNodes.Count == 0)
                return "Ez a művelet már nem jelenik meg külön az új tervben. A lekérdezés ugyanazt a feladatot más lépésekkel végezheti el.";
            return string.Join(" ", SuggestedNodes.Select(n => n.NodeType).Distinct().Select(PlanOperatorGuide.Describe));
        }
    }
    public static IReadOnlyList<PlanChangeStory> Create(PlanNode original, PlanNode suggested)
    {
        static IEnumerable<PlanNode> Walk(PlanNode n)
        {
            yield return n;
            foreach (var c in n.Children)
                foreach (var d in Walk(c))
                    yield return d;
        }
        static string Group(PlanNode n) => n.NodeType.Contains("Scan") && n.RelationName is { Length: > 0 } name
            ? "Tábla: " + name : n.NodeType is "Nested Loop" or "Hash Join" or "Merge Join" ? "Táblák összekapcsolása"
            : n.NodeType.Contains("Sort") ? "Rendezés" : n.NodeType;
        static string Describe(IEnumerable<PlanNode> nodes) => string.Join(" + ", nodes.GroupBy(n => n.NodeType).OrderBy(g => g.Key).Select(g => g.Key + (g.Count() > 1 ? $" ({g.Count()} db)" : "")));
        var a = Walk(original).GroupBy(Group).ToDictionary(g => g.Key, g => g.ToArray());
        var b = Walk(suggested).GroupBy(Group).ToDictionary(g => g.Key, g => g.ToArray());
        return a.Keys.Union(b.Keys).Select(key =>
        {
            var left = a.GetValueOrDefault(key) ?? [];
            var right = b.GetValueOrDefault(key) ?? [];
            string before = Describe(left), after = Describe(right);
            if (before == after)
                return null;
            string title = key.StartsWith("Tábla: ") ? $"Másként olvassuk a(z) {key[7..]} táblát"
                : key == "Táblák összekapcsolása" ? "Megváltozott a táblák összekapcsolásának módja"
                : key == "Rendezés" ? "Megváltozott a rendezési munka szerkezete"
                : left.Length == 0 ? $"Új művelet: {key}" : right.Length == 0 ? $"Már nem szerepel: {key}" : $"Megváltozott: {key}";
            string help = string.Join("\n\n", left.Concat(right).Select(n => n.NodeType).Distinct().Select(type => type + ": " + PlanOperatorGuide.Describe(type)));
            return new PlanChangeStory(title, before.Length == 0 ? "Nem szerepel" : before, after.Length == 0 ? "Nem szerepel" : after,
                help, left, right);
        }).Where(s => s is not null).Cast<PlanChangeStory>()
          .OrderByDescending(s => s.Title.StartsWith("Másként") || s.Title.Contains("összekapcsolás"))
          .ToArray();
    }
}
