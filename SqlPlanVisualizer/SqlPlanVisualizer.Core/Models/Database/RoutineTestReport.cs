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
    string Message, bool HasObservableResult = true)
{
    public bool ResultsMatch => Benchmark is not null && HasObservableResult && ResultCheck.Status == ResultCheckStatus.MatchingRows &&
        ResultCheck.OriginalRows is >= 0 && ResultCheck.OriginalRows == ResultCheck.SuggestedRows;
    public bool Verified => ResultsMatch && ResultCheck.OriginalRows is > 0;
    public int SqlNumber { get; init; }
    public RewriteExecutionReport? Execution { get; init; }
    public string OriginalSql { get; init; } = "";
    public string SuggestedSql { get; init; } = "";
}

public sealed record RoutineTestReport(string RequestFingerprint, IReadOnlyList<RoutineCaseTestReport> Cases,
    DateTimeOffset CapturedAt, string TestTarget, string Message)
{
    public bool Completed => Cases.Count > 0 && Cases.All(test => test.Benchmark is not null);
    public bool NeedsNonEmptyCase => Completed && Cases.All(test => test.ResultsMatch) &&
        Cases.GroupBy(test => test.SqlNumber).Any(group => !group.Any(test => test.Verified));
    public bool CanApply => Completed && Cases.All(test => test.ResultsMatch) &&
        Cases.GroupBy(test => test.SqlNumber).All(group => group.Any(test => test.Verified));
    public string Method => "Csak a kiemelt SELECT-eket futtattuk, az eredeti és a javasolt változatot azonos tesztértékekkel. " +
        "Az eredmények és az idők ezekre a lekérdezésekre vonatkoznak; a teljes rutint nem futtattuk.";
}
