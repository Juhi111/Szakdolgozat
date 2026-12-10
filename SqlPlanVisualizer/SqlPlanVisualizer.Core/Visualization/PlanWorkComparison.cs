using SqlPlanVisualizer.Core.Models;
using System.Globalization;
namespace SqlPlanVisualizer.Core.Visualization;

public static class PlanWorkComparison
{
    private static IEnumerable<PlanNode> Nodes(PlanNode root)
    {
        yield return root;
        foreach (var child in root.Children)
            foreach (var node in Nodes(child))
                yield return node;
    }
    // Az egyezéshez azonos részfa és feltételek kellenek; a művelet neve vagy fán belüli helye önmagában nem elég.
    private static string Signature(PlanNode node) => System.Text.Json.JsonSerializer.Serialize(new
    {
        node.NodeType,
        node.RelationName,
        Properties = node.AdditionalProperties.Where(p => new[] { "Schema", "Alias", "Index Name", "Join Type", "Strategy", "Filter", "Index Cond", "Hash Cond", "Merge Cond", "Join Filter", "Group Key", "Sort Key", "Subplan Name", "Parent Relationship" }.Contains(p.Key)).OrderBy(p => p.Key).Select(p => new { p.Key, Value = p.Value.ToString() }),
        Children = node.Children.Select(Signature)
    });
    private static string N(double? value) => value is double n && double.IsFinite(n) ? n.ToString("N3", CultureInfo.GetCultureInfo("hu-HU")) : "nincs adat";
    private static double? Work(PlanNode n) => n.ActualTotalTime is double t && n.ActualLoops is double loops && double.IsFinite(t) && double.IsFinite(loops) && t >= 0 && loops >= 0 && double.IsFinite(t * loops) ? t * loops : null;
    public static string Describe(PlanNode before, PlanNode after)
    {
        var a = Nodes(before).ToArray();
        var b = Nodes(after).ToArray();
        if (a.Concat(b).Any(n => n.NodeType.StartsWith("Gather", StringComparison.Ordinal) || n.AdditionalProperties.TryGetValue("Parallel Aware", out var p) && p.ToString().Equals("True", StringComparison.OrdinalIgnoreCase)))
            return "Párhuzamos tervnél nem rangsoroljuk a műveleteket összesített időnyereség szerint. A teljes futásidőmérés és az egyes műveletek adatai külön vizsgálhatók.";
        var left = a.GroupBy(Signature).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var right = b.GroupBy(Signature).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
        var pairs = left.Where(p => right.ContainsKey(p.Key)).Select(p => (Before: p.Value, After: right[p.Key])).Where(p => Work(p.Before) is not null && Work(p.After) is not null)
            .OrderByDescending(p => Work(p.Before) - Work(p.After)).Take(5).ToArray();
        if (pairs.Length == 0)
            return "A megváltozott tervben nem találtunk egyértelműen összevethető, mért műveletpárt. Ezért a teljes időnyereséget nem bontjuk fel műveletekre. Az átírások külön mérése mutathatja meg, melyik lépés után csökkent a futásidő.";
        return "Azonos szerkezetű és feltételű műveletek megfigyelései (legnagyobb összesített időcsökkenés elöl):\n\n" + string.Join("\n\n", pairs.Select(p =>
            $"{PlanStructureComparison.Key(p.Before)}: végrehajtásszám {p.Before.ActualLoops:N3} → {p.After.ActualLoops:N3}; sor/végrehajtás {N(p.Before.ActualRows)} → {N(p.After.ActualRows)}; összesített műveletidő {Work(p.Before):N3} → {Work(p.After):N3} ms.")) +
            "\n\nAz idő átlagos műveletidő × végrehajtásszám, a gyermekekkel együtt. A kiválasztott tervek egy-egy futásból származnak, ezek nem csomópontonkénti mediánok. Az értékek nem adhatók össze, és nem bizonyítják, hogy a teljes gyorsulást ezek a műveletek okozták.";
    }
}
