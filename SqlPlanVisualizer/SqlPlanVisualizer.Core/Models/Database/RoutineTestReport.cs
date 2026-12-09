using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Models.Database;

public sealed record RoutineTestCase(string Name, IReadOnlyList<string> Arguments);

public sealed record RoutineTestRequest(DatabaseRoutine Routine, string OriginalDefinition, string ReplacementDefinition,
    IReadOnlyList<RoutineTestCase> Cases, int MeasurementPairs = 5)
{
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
        new { Routine, OriginalDefinition, ReplacementDefinition, Cases, MeasurementPairs }))));
}

public sealed record RoutineCaseTestReport(string Name, QueryResultCheck ResultCheck, QueryBenchmark? Benchmark,
    string Message, bool HasObservableResult = false, int ComparedTableCount = 0)
{
    public bool Verified => Benchmark is not null && HasObservableResult && ResultCheck.Status == ResultCheckStatus.MatchingRows;
}

public sealed record RoutineTestReport(string RequestFingerprint, IReadOnlyList<RoutineCaseTestReport> Cases,
    DateTimeOffset CapturedAt, string TestTarget, string Message)
{
    public bool Completed => Cases.Count > 0 && Cases.All(test => test.Benchmark is not null);
    public bool CanApply => Completed && Cases.All(test => test.Verified);
    public string Method => "A teljes rutinokat azonos kiinduló tesztadatokon futtattuk. Egy bemelegítő pár után felváltva mértük az eredeti és a javasolt változatot. " +
        "Az idő a teljes hívást és az eredmény átvételét is tartalmazza. Minden futás után visszaállítottuk a tranzakció adatait; a tesztmásolatokat a végén eltávolítottuk. " +
        "Az ellenőrzés a megadott tesztesetekre vonatkozik.";
}
