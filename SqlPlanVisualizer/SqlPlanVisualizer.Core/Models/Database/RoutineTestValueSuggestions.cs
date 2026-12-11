namespace SqlPlanVisualizer.Core.Models.Database;

/// <summary>Adatmintából, megadott értékekből és alapértékekből összeállított teszteset; a SELECT eredményét csak a mérés ellenőrzi.</summary>
public sealed record RoutineSuggestedTestCase(string Name, IReadOnlyList<string> Arguments, string SourceDescription);

public sealed record RoutineTestValueSuggestions(IReadOnlyList<RoutineSuggestedTestCase> Cases, string Message);
