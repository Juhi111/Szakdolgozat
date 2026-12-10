using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Visualization;

public sealed record PlanGraphNode(PlanNode Node, string Path, double X, double Y, bool Collapsed);
public sealed record PlanGraphEdge(PlanGraphNode Parent, PlanGraphNode Child);
public sealed record PlanGraph(IReadOnlyList<PlanGraphNode> Nodes, IReadOnlyList<PlanGraphEdge> Edges, double Width, double Height)
{
    public const double CardWidth = 236;
    public const double CardHeight = 150;

    // Az összecsukott részfa egy levél helyét foglalja; a szülőkártyák a gyermekeik fölé, középre kerülnek.
    public static PlanGraph Build(PlanNode root, ISet<PlanNode>? collapsed = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        var nodes = new List<PlanGraphNode>();
        var edges = new List<PlanGraphEdge>();
        int leaf = 0;
        PlanGraphNode Visit(PlanNode node, string path, int depth)
        {
            bool hidden = node.Children.Count > 0 && collapsed?.Contains(node) == true;
            var children = hidden ? [] : node.Children.Select((child, i) => Visit(child, $"{path}.{i + 1}", depth + 1)).ToArray();
            double x = children.Length == 0 ? 24 + leaf++ * 264 : (children[0].X + children[^1].X) / 2;
            var item = new PlanGraphNode(node, path, x, 24 + depth * 206, hidden);
            nodes.Add(item);
            edges.AddRange(children.Select(child => new PlanGraphEdge(item, child)));
            return item;
        }
        Visit(root, "1", 0);
        return new(nodes, edges, nodes.Max(n => n.X) + CardWidth + 24, nodes.Max(n => n.Y) + CardHeight + 24);
    }
}
