using System.Text.Json;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Practice;

public sealed class PracticeNode
{
    public string NodeType { get; init; } = "";
    public string? RelationName { get; init; }
    public double? PlanRows { get; init; }
    public double? ActualRows { get; init; }
    public double? ActualLoops { get; init; }
    public double? ActualTotalTime { get; init; }
    public double? TotalCost { get; init; }
    public Dictionary<string, JsonElement> Extra { get; init; } = new();
    public PracticeNode[] Children { get; init; } = [];
    /// <summary>A tananyag mintafáját a közös tervmodellre másolja, így ugyanaz a rajzoló kezeli, mint az EXPLAIN-terveket.</summary>
    public PlanNode ToPlanNode()
    {
        var node = new PlanNode
        {
            NodeType = NodeType,
            RelationName = RelationName,
            PlanRows = PlanRows,
            ActualRows = ActualRows,
            ActualLoops = ActualLoops,
            ActualTotalTime = ActualTotalTime,
            TotalCost = TotalCost,
            Children = Children.Select(c => c.ToPlanNode()).ToList()
        };
        foreach (var pair in Extra)
            node.AdditionalProperties.Add(pair.Key, pair.Value.Clone());
        return node;
    }
}
public sealed record PracticeOption(string Id, string Text, string Feedback);
public sealed class PracticeExercise
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Topic { get; init; } = "";
    public string Level { get; init; } = "";
    public string Sql { get; init; } = "";
    public string Context { get; init; } = "";
    public string Question { get; init; } = "";
    public string Kind { get; init; } = "choice";
    public PracticeNode Plan { get; init; } = new();
    public PracticeNode? ComparisonPlan { get; init; }
    public PracticeOption[] Options { get; init; } = [];
    public string Answer { get; init; } = "";
    public string Hint { get; init; } = "";
    public string Explanation { get; init; } = "";
    public string ArticleId { get; init; } = "";
}
