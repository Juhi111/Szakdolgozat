namespace SqlPlanVisualizer.Core.Models.Database;

/// <summary>Adatból választott tesztértékek; csak a felsorolt eredeti SELECT-eknél találtunk velük sort.</summary>
public sealed record RoutineSuggestedTestCase(string Name, IReadOnlyList<string> Arguments,
    IReadOnlyList<int> NonEmptySqlNumbers, string SourceDescription);

public sealed record RoutineTestValueSuggestions(IReadOnlyList<RoutineSuggestedTestCase> Cases, string Message);
