namespace SqlPlanVisualizer.Core.Models.Occurrences;

public sealed record SemanticObservation(string RuleId, string Title, string Description,
    string Recommendation, int? SourceOffset);
