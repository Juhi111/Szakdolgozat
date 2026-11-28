using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Visualization;

/// <summary>Counts operator kinds, relations and named indexes. Does not claim one-to-one node matching.</summary>
public static class PlanStructureComparison
{
    public static string Key(PlanNode node)
    {
        string index = node.AdditionalProperties.TryGetValue("Index Name", out var value) ? value.ToString() : "";
        return string.Join(" • ", new[] { node.NodeType, node.RelationName, index }.Where(s => !string.IsNullOrEmpty(s)));
    }
    public static Dictionary<string, int> Counts(PlanNode root)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var nodes = new Stack<PlanNode>(); nodes.Push(root);
        while (nodes.TryPop(out var node)) { string key = Key(node); result[key] = result.GetValueOrDefault(key) + 1; foreach (var child in node.Children) nodes.Push(child); }
        return result;
    }
    public static HashSet<string> ChangedKeys(PlanNode before, PlanNode after)
    {
        var a = Counts(before); var b = Counts(after);
        return a.Keys.Union(b.Keys).Where(key => a.GetValueOrDefault(key) != b.GetValueOrDefault(key)).ToHashSet(StringComparer.Ordinal);
    }
    public static string Describe(PlanNode before, PlanNode after)
    {
        var a = Counts(before); var b = Counts(after); var changed = ChangedKeys(before, after);
        if (changed.Count == 0) return "A művelettípusok, táblák és megnevezett indexek darabszáma nem változott. A feltételek, kapcsolatok és futásidők ettől még eltérhetnek.";
        var descriptions = changed.Order().Select(key =>
        {
            int oldCount = a.GetValueOrDefault(key), newCount = b.GetValueOrDefault(key);
            string type = key.Split(" • ")[0];
            string change = oldCount == 0 ? "Újonnan jelent meg a javasolt tervben." : newCount == 0 ? "A javasolt tervben már nem szerepel." : newCount < oldCount ? "Kevesebb ilyen művelet szerepel a javasolt tervben." : "Több ilyen művelet szerepel a javasolt tervben.";
            return $"{key}: {oldCount} → {newCount}. {change} {PlanOperatorGuide.Describe(type)}";
        });
        return "Hogyan változott a végrehajtás?\n\n" + string.Join("\n\n", descriptions) +
            "\n\nA darabszám változása nem azonos a feldolgozott munka vagy a futásidő változásával. A gyorsulást a teljes lekérdezés méréséből értékeljük; nem egyetlen új vagy eltűnt műveletnek tulajdonítjuk. A lila keret műveletcsoportokat jelöl, nem egyedi csomópontok párosítását.";
    }
}
