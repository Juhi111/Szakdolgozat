namespace SqlPlanVisualizer.Core.Models;

public static class PlanTraversal
{
    // A gráffal azonos útvonalakat ad, elrendezés és a csomópontok másolása nélkül.
    public static IEnumerable<(TNode Node, string Path)> WithPaths<TNode>(TNode root, Func<TNode, IReadOnlyList<TNode>> getChildren)
    {
        return Visit(root, "1");

        IEnumerable<(TNode Node, string Path)> Visit(TNode node, string path)
        {
            var children = getChildren(node);
            for (int i = 0; i < children.Count; i++)
                foreach (var descendant in Visit(children[i], $"{path}.{i + 1}"))
                    yield return descendant;
            yield return (node, path);
        }
    }
}
