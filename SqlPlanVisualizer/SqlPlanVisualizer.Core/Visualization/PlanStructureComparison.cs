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
        return "Eltérő darabszámú műveletek (eredeti → javasolt):\n" + string.Join("\n", changed.Order().Select(key => $"{key}: {a.GetValueOrDefault(key)} → {b.GetValueOrDefault(key)}")) + "\nA lila keret ezeket a műveletcsoportokat jelöli, nem egyedi csomópontok párosítását.";
    }
}
