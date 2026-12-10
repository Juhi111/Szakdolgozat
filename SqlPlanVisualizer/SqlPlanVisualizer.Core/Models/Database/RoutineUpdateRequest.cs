namespace SqlPlanVisualizer.Core.Models.Database;

/// <summary>A katalógusból betöltött eredeti és a felhasználónak megmutatott új definíció.</summary>
public sealed record RoutineUpdateRequest(DatabaseRoutine Routine, string OriginalDefinition, string ReplacementDefinition)
{
    public bool RequiresRelationalMetadata { get; init; }
}
