namespace SqlPlanVisualizer.Core.Models.Database;

/// <summary>Az egyedi kereső és a tömeges munkafelület közös előkészítésének eredménye.</summary>
public sealed record RoutineDiscoveryResult(IReadOnlyList<RoutineOptimizationPlan> Plans,
    IReadOnlyList<RoutineOptimizationSkip> Skipped, int UnchangedCount, int BlockedCount, int InvalidCount);

public sealed record RoutineOptimizationSkip(string Signature, string Reason);
