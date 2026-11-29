using SqlPlanVisualizer.Core.Models;
using System.Globalization;

namespace SqlPlanVisualizer.Core.Visualization;

public sealed record PlanNodeBar(string Label, string Metrics, double Width, bool IsOriginal);

/// <summary>Side-by-side operator groups, not causal attribution or node pairing.</summary>
public sealed record PlanChangeCard(string Title, string Explanation, IReadOnlyList<PlanNodeBar> Bars)
{
    public string Key { get; init; } = "";
    public double WorkWeight { get; init; }
    public bool IsStructuralChange { get; init; }
    private static double Work(PlanNode n) => Time(n) is double t && n.ActualLoops is double loops && loops >= 0 && double.IsFinite(t * loops) ? t * loops : 0;
    private static string N(double? value) => value is double n && double.IsFinite(n) ? n.ToString("N3", CultureInfo.GetCultureInfo("hu-HU")) : "nincs adat";
    private static IEnumerable<(PlanNode Node, string Path)> Walk(PlanNode node, string path = "1")
    {
        yield return (node, path);
        for (int i = 0; i < node.Children.Count; i++)
            foreach (var child in Walk(node.Children[i], $"{path}.{i + 1}")) yield return child;
    }
    private static double? Time(PlanNode node) => node.ActualTotalTime is double t && double.IsFinite(t) && t >= 0 ? t : null;
    public static IReadOnlyList<PlanChangeCard> Create(PlanNode before, PlanNode after)
    {
        var a = Walk(before).ToArray(); var b = Walk(after).ToArray();
        double max = a.Concat(b).Select(n => Time(n.Node) ?? 0).DefaultIfEmpty(0).Max();
        var left = a.GroupBy(n => PlanStructureComparison.Key(n.Node)).ToDictionary(g => g.Key, g => g.ToArray());
        var right = b.GroupBy(n => PlanStructureComparison.Key(n.Node)).ToDictionary(g => g.Key, g => g.ToArray());
        return left.Keys.Union(right.Keys).OrderByDescending(k => !left.ContainsKey(k) || !right.ContainsKey(k))
            .ThenByDescending(k => a.Concat(b).Where(n => PlanStructureComparison.Key(n.Node) == k).Max(n => Time(n.Node) ?? 0))
            .Select(key =>
            {
                var oldNodes = left.GetValueOrDefault(key) ?? [];
                var newNodes = right.GetValueOrDefault(key) ?? [];
                string state = oldNodes.Length == 0 ? "Új műveletcsoport" : newNodes.Length == 0 ? "Elhagyott műveletcsoport" : "Mindkét tervben szerepel";
                string explanation = newNodes.Length == 0 ? "Ez a műveletcsoport már nem szerepel az új tervben. A korábbi ideje nem azonos a megtakarított idővel. "
                    : oldNodes.Length == 0 ? "Az új terv ezt a műveletet is használja. Ez más műveletek munkáját válthatja ki. "
                    : "Az azonos típushoz, táblához és indexhez tartozó csomópontokat együtt mutatjuk; ez nem egyenkénti megfeleltetés. A feltételek és a gyermekműveletek eltérhetnek. ";
                var bars = oldNodes.Select(n => Bar(n, true)).Concat(newNodes.Select(n => Bar(n, false))).ToArray();
                return new PlanChangeCard($"{key} — {state} ({oldNodes.Length} → {newNodes.Length})", explanation + PlanOperatorGuide.Describe((oldNodes.FirstOrDefault().Node ?? newNodes[0].Node).NodeType), bars) { Key = key, IsStructuralChange = oldNodes.Length != newNodes.Length, WorkWeight = oldNodes.Concat(newNodes).Select(n => Work(n.Node)).DefaultIfEmpty(0).Max() };
            }).ToArray();

        PlanNodeBar Bar((PlanNode Node, string Path) item, bool original) => new(
            $"{(original ? "Eredeti" : "Javasolt")} · {item.Node.NodeType}",
            $"Átlagos idő: {N(Time(item.Node))} ms/végrehajtás · Végrehajtások: {N(item.Node.ActualLoops)} · Sor/végrehajtás: {N(item.Node.ActualRows)}",
            max > 0 ? 300 * ((Time(item.Node) ?? 0) / max) : 0, original);
    }
}
