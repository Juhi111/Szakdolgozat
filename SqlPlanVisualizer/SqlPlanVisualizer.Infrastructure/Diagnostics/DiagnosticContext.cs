namespace SqlPlanVisualizer.Infrastructure.Diagnostics;

public enum DiagnosticPhase
{
    Connecting, Preparing, CheckingResults, WarmingOriginal, WarmingSuggested,
    MeasuringOriginal, MeasuringSuggested, Closing, RoutineSelect
}

/// <summary>Csak műszaki azonosítók: nincs SQL, rutinnév, paraméterérték vagy kapcsolatadat.</summary>
public sealed record DiagnosticContext(Guid OperationId, DiagnosticPhase Phase, long ElapsedMilliseconds,
    double? TimeoutMilliseconds = null, int? Round = null, int? CaseNumber = null, int? SelectNumber = null);
