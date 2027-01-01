using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Models.Database;

public sealed record RoutineTestCase(string Name, IReadOnlyList<string> Arguments);

public sealed record RoutineTestRequest(DatabaseRoutine Routine, string OriginalDefinition, string ReplacementDefinition,
    IReadOnlyList<RoutineTestCase> Cases, int MeasurementPairs = RewriteMeasurementPolicy.DefaultPairs)
{
    public const int MaximumCases = 20;

    /// <summary>A rutin, a két definíció és a mérési bemenetek azonosítója; módosított tesztkéréshez más jelentés tartozik.</summary>
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
        new { Routine, OriginalDefinition, ReplacementDefinition, Cases, MeasurementPairs }))));
}

public sealed record RoutineCaseTestReport(string Name, QueryResultCheck ResultCheck, QueryBenchmark? Benchmark,
    string Message)
{
    public bool ResultsMatch => ResultCheck.Status == ResultCheckStatus.MatchingRows &&
        ResultCheck.OriginalRows is >= 0 && ResultCheck.OriginalRows == ResultCheck.SuggestedRows;
    public bool Verified => Benchmark is not null && ResultsMatch && ResultCheck.OriginalRows is > 0;
    public int SqlNumber { get; init; }
    public RewriteExecutionReport? Execution { get; init; }
    public string OriginalSql { get; init; } = "";
    public string SuggestedSql { get; init; } = "";
}

public enum RoutineTestOutcome { VerificationFailed, MeasurementIncomplete, NeedsNonEmptyCase, Verified }

public sealed record RoutineTestReport(string RequestFingerprint, IReadOnlyList<RoutineCaseTestReport> Cases,
    DateTimeOffset CapturedAt, string TestTarget, string Message)
{
    public bool Completed => Cases.Count > 0 && Cases.All(test => test.Benchmark is not null);
    // Minden esetnek egyeznie kell, de a nem üres igazolás SELECT-enként legalább egy esetből is elegendő.
    public RoutineTestOutcome Outcome
    {
        get
        {
            if (Cases.Count == 0 || Cases.Any(test => !test.ResultsMatch)) return RoutineTestOutcome.VerificationFailed;
            if (!Completed) return RoutineTestOutcome.MeasurementIncomplete;
            return Cases.GroupBy(test => test.SqlNumber).All(group => group.Any(test => test.Verified))
                ? RoutineTestOutcome.Verified : RoutineTestOutcome.NeedsNonEmptyCase;
        }
    }
    public bool NeedsNonEmptyCase => Outcome == RoutineTestOutcome.NeedsNonEmptyCase;
    public bool CanApply => Outcome == RoutineTestOutcome.Verified;
}
