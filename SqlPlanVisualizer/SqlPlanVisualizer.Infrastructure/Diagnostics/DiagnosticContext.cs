namespace SqlPlanVisualizer.Infrastructure.Diagnostics;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<DiagnosticPhase>))]
public enum DiagnosticPhase
{
    Connecting, Preparing, CheckingResults, WarmingOriginal, WarmingSuggested,
    MeasuringOriginal, MeasuringSuggested, Closing, RoutineSelect, SavingRoutine
}

/// <summary>Csak műszaki azonosítók: nincs SQL, rutinnév, paraméterérték vagy kapcsolatadat.</summary>
public sealed record DiagnosticContext(Guid OperationId, DiagnosticPhase Phase, long ElapsedMilliseconds,
    double? TimeoutMilliseconds = null, int? Round = null, int? CaseNumber = null, int? SelectNumber = null);
