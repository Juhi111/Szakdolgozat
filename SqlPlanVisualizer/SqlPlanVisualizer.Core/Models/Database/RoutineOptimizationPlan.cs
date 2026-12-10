using SqlPlanVisualizer.Core.Interfaces;

namespace SqlPlanVisualizer.Core.Models.Database;

public sealed record RoutineInputParameter(string Name, string SqlType, string Mode = "IN");

/// <summary>A megjelenített SQL az eredeti változóneveket, az ellenőrizhető javaslat védett paraméterhivatkozásokat tartalmazhat.</summary>
public sealed record RoutineSqlChange(int Number, string Context, string OriginalSql, string SuggestedSql, SqlRewriteSuggestion Suggestion)
{
    public string Title => $"SQL {Number} · {Suggestion.Title}";
    public string Explanation => Suggestion.BriefExplanation;
    public bool CanTest { get; init; } = true;
    public string TestBlockReason { get; init; } = "";
    /// <summary>A szimbolikus SELECT védett helyőrzőinek kapcsolata a rutin bemeneti paramétereivel.</summary>
    public IReadOnlyDictionary<int, int> InputBindings { get; init; } = new Dictionary<int, int>();
    public IReadOnlyList<string> UnqualifiedInputNames { get; init; } = [];
}

/// <summary>Az egyedi és a tömeges rutinmunkamenet ugyanazt a teljes definíciós tervet használja.</summary>
public sealed record RoutineOptimizationPlan(RoutineSource Source, string Language, IReadOnlyList<RoutineInputParameter> Parameters,
    IReadOnlyList<RoutineSqlChange> Changes, string ReplacementDefinition, IReadOnlyList<string> Notices, bool CanTest, string TestBlockReason)
{
    public bool HasChanges => Changes.Count > 0;
    public RoutineUpdateRequest Update => new(Source.Routine, Source.Definition, ReplacementDefinition)
    {
        RequiresRelationalMetadata = Changes.Any(change => change.Suggestion.RequiresRelationalMetadata ||
            change.Suggestion.AppliedSteps.Any(step => step.RequiresRelationalMetadata))
    };
}
