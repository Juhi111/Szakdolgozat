using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Visualization;

/// <summary>Műveletfajtákat, táblákat és névvel hivatkozott indexeket számol. Nem állít egy-egy értelmű csomópontegyezést.</summary>
public static class PlanStructureComparison
{
    /// <summary>Művelettípus, séma, tábla és index szerint csoportosít; az alias önmagában nem hoz létre új műveletcsoportot.</summary>
    public static string Key(PlanNode node)
    {
        string index = node.AdditionalProperties.TryGetValue("Index Name", out var value) ? value.ToString() : "";
        string schema = node.AdditionalProperties.TryGetValue("Schema", out value) ? value.ToString() : "";
        return string.Join(" • ", new[] { node.NodeType, schema, node.RelationName, index }.Where(s => !string.IsNullOrEmpty(s)));
    }
    /// <summary>A teljes fában megszámolja a műveletcsoportok előfordulásait, hogy az ismétlődő műveletek is számítsanak.</summary>
    public static Dictionary<string, int> Counts(PlanNode root)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var nodes = new Stack<PlanNode>();
        nodes.Push(root);
        while (nodes.TryPop(out var node))
        {
            string key = Key(node);
            result[key] = result.GetValueOrDefault(key) + 1;
            foreach (var child in node.Children)
                nodes.Push(child);
        }
        return result;
    }
    /// <summary>Azokat a csoportokat adja vissza, amelyek darabszáma eltér a két tervben.</summary>
    public static HashSet<string> ChangedKeys(PlanNode before, PlanNode after)
    {
        var a = Counts(before);
        var b = Counts(after);
        return a.Keys.Union(b.Keys).Where(key => a.GetValueOrDefault(key) != b.GetValueOrDefault(key)).ToHashSet(StringComparer.Ordinal);
    }
}
