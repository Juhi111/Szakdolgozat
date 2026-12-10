using System.Text.Json;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Visualization;

namespace SqlPlanVisualizer.Core.Practice;

public static class PracticeCatalog
{
    // Minden gyakorláshoz új modellek készülnek, így egy terv kijelölése vagy kinyitása nem módosít másik gyakorlást.
    public static IReadOnlyList<PracticeExercise> Load()
    {
        var assembly = typeof(PracticeCatalog).Assembly;
        using var stream = assembly.GetManifestResourceStream("SqlPlanVisualizer.Core.Practice.Content.exercises.json")!;
        var exercises = JsonSerializer.Deserialize<PracticeExercise[]>(stream) ?? [];
        if (exercises.Length == 0 || exercises.Select(e => e.Id).Distinct().Count() != exercises.Length)
            throw new InvalidDataException("Hiányzó vagy ismétlődő gyakorlófeladat.");
        foreach (var e in exercises)
        {
            if (new[] { e.Id, e.Title, e.Topic, e.Level, e.Sql, e.Context, e.Question, e.Hint, e.Explanation }.Any(string.IsNullOrWhiteSpace) ||
                KnowledgeCatalog.Find(e.ArticleId) is null || e.Kind is not ("node" or "choice"))
                throw new InvalidDataException($"Hiányos gyakorlófeladat: {e.Id}");
            var nodes = PlanGraph.Build(e.Plan.ToPlanNode()).Nodes;
            foreach (var graph in new[] { e.Plan, e.ComparisonPlan }.OfType<PracticeNode>())
                foreach (var n in PlanGraph.Build(graph.ToPlanNode()).Nodes.Select(n => n.Node))
                    if (string.IsNullOrWhiteSpace(n.NodeType) || new[] { n.ActualRows, n.PlanRows, n.ActualLoops, n.ActualTotalTime, n.TotalCost }.Any(v => v is double d && (!double.IsFinite(d) || d < 0)))
                        throw new InvalidDataException($"Hibás tervadat: {e.Id}");
            if (e.Kind == "node" ? !nodes.Any(n => n.Path == e.Answer) :
                e.Options.Length < 2 || e.Options.Select(o => o.Id).Distinct().Count() != e.Options.Length ||
                !e.Options.Any(o => o.Id == e.Answer) || e.Options.Any(o => string.IsNullOrWhiteSpace(o.Id) || string.IsNullOrWhiteSpace(o.Text) || string.IsNullOrWhiteSpace(o.Feedback)))
                throw new InvalidDataException($"Hibás megoldókulcs: {e.Id}");
        }
        return Array.AsReadOnly(exercises);
    }
}
