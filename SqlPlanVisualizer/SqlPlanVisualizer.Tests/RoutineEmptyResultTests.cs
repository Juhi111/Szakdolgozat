using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineEmptyResultTests
{
    [Fact]
    public void OutcomeDistinguishesFailedVerificationIncompleteMeasurementAndMissingCoverage()
    {
        Assert.Equal(RoutineTestOutcome.VerificationFailed, Report().Outcome);
        Assert.Equal(RoutineTestOutcome.MeasurementIncomplete, Report(Case(1, 3, 3) with { Benchmark = null }).Outcome);
        Assert.Equal(RoutineTestOutcome.NeedsNonEmptyCase, Report(Case(1, 3, 3), Case(2, 0, 0)).Outcome);
        Assert.Equal(RoutineTestOutcome.Verified, Report(Case(1, 0, 0), Case(1, 3, 3)).Outcome);
        var mismatch = Case(1, 3, 4) with { Benchmark = null };
        Assert.Equal(RoutineTestOutcome.VerificationFailed, Report(Case(1, 3, 3), mismatch).Outcome);
    }

    [Fact]
    public void EmptyMatchingRowsAreRecordedButCannotAuthorizeRoutineApply()
    {
        var row = Case(1, 0, 0);
        var report = Report(row);

        Assert.True(row.ResultsMatch);
        Assert.False(row.Verified);
        Assert.True(report.Completed);
        Assert.True(report.NeedsNonEmptyCase);
        Assert.False(report.CanApply);
    }

    [Fact]
    public void EmptyBoundaryCaseCanAccompanyNonEmptyMatchingCaseForTheSameSelect()
    {
        var report = Report(Case(1, 0, 0), Case(1, 4, 4));

        Assert.True(report.CanApply);
        Assert.False(report.NeedsNonEmptyCase);
        Assert.Single(report.Cases.Where(test => test.Verified));
    }

    [Fact]
    public void EachChangedSelectNeedsItsOwnNonEmptyCase()
    {
        var report = Report(Case(1, 5, 5), Case(2, 0, 0), Case(2, 0, 0));

        Assert.True(report.NeedsNonEmptyCase);
        Assert.False(report.CanApply);
        var covered = Report(report.Cases.Concat([Case(2, 3, 3)]).ToArray());
        Assert.True(covered.CanApply);
        Assert.False(covered.NeedsNonEmptyCase);
    }

    [Theory]
    [InlineData(ResultCheckStatus.Different)]
    [InlineData(ResultCheckStatus.Inconclusive)]
    [InlineData(ResultCheckStatus.NotChecked)]
    public void APositiveCaseDoesNotHideAnotherFailedCheck(ResultCheckStatus status)
    {
        var failed = Case(1, 3, 3) with { ResultCheck = new(status, "Nem igazolt", 3, 3) };
        var report = Report(Case(1, 3, 3), failed);

        Assert.False(failed.ResultsMatch);
        Assert.False(report.CanApply);
        Assert.False(report.NeedsNonEmptyCase);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(0L, null)]
    [InlineData(null, 1L)]
    [InlineData(-1L, -1L)]
    [InlineData(1L, 2L)]
    public void UnknownOrInvalidCountsDoNotCountAsMatchingEvidence(long? original, long? suggested)
    {
        var row = Case(1, original, suggested);
        var report = Report(Case(1, 3, 3), row);

        Assert.False(row.ResultsMatch);
        Assert.False(row.Verified);
        Assert.False(report.CanApply);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnmeasuredOrUnobservableCaseCannotBeHiddenByAnotherSuccessfulCase(bool missingMeasurement)
    {
        var row = Case(1, 3, 3);
        row = missingMeasurement ? row with { Benchmark = null } : row with { HasObservableResult = false };

        Assert.False(row.Verified);
        Assert.False(Report(Case(1, 3, 3), row).CanApply);
    }

    [Fact]
    public void NoCasesCannotAuthorizeApply()
    {
        var report = Report();
        Assert.False(report.Completed);
        Assert.False(report.NeedsNonEmptyCase);
        Assert.False(report.CanApply);
    }

    [Theory]
    [InlineData(6.667, 0.058)]
    [InlineData(0.058, 6.667)]
    [InlineData(0.184, 0.115)]
    [InlineData(0.0, 0.0)]
    public void EmptyResultsNeverProducePercentageOrDirectionalPerformanceClaims(double original, double suggested)
    {
        var benchmark = Benchmark(original, suggested);
        var empty = new QueryResultCheck(ResultCheckStatus.MatchingRows, "Egyeznek", 0, 0);

        Assert.Contains("üres eredményt", empty.Description);
        Assert.DoesNotContain("Egyeznek", empty.Description);
        Assert.Contains("nem ítélhető meg", benchmark.Assess(empty));
        foreach (string text in new[] { benchmark.BriefAssessment(empty), benchmark.Assess(empty) })
        {
            Assert.Contains("üres", text);
            Assert.Contains("találatot adó tesztértékeket", text);
            Assert.DoesNotContain("%", text);
            Assert.DoesNotContain("rövidebb", text);
            Assert.DoesNotContain("hosszabb", text);
            Assert.DoesNotContain("kedvezőbbnek", text);
            Assert.DoesNotContain("csökkent", text);
        }
        // A nyers mérési idők továbbra is elérhetők a terv- és a részletes mérési nézetekben.
        Assert.Equal(original, benchmark.OriginalMedian);
        Assert.Equal(suggested, benchmark.SuggestedMedian);
    }

    [Fact]
    public void ExperimentalEmptyResultsKeepTheirLabelWithoutClaimingSpeedup()
    {
        string text = Benchmark(100, 1).BriefAssessment(new(ResultCheckStatus.MatchingRows, "", 0, 0), true);

        Assert.StartsWith("Kísérleti SQL.", text);
        Assert.Contains("Mindkét eredmény üres", text);
        Assert.DoesNotContain("%", text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyComparisonSummariesDoNotFallBackToTimingRatios(bool experimental)
    {
        var plan = new ExecutionPlan(1, new PlanNode());
        var analysis = new CombinedAnalysisResult(new(new SqlStatementSummary(), plan), [], []);
        var suggestion = new SqlRewriteSuggestion
        {
            RuleId = "test",
            Title = "Test",
            OriginalSql = "SELECT id FROM t",
            SuggestedSql = "SELECT id FROM t",
            Explanation = "",
            Preconditions = "",
            IsExperimental = experimental
        };
        var comparison = new SqlRewriteComparison(analysis, suggestion, plan, [], [], new() { StatementIndex = 1 })
        {
            Execution = new(new(ResultCheckStatus.MatchingRows, "", 0, 0), Benchmark(), "", "", DateTimeOffset.UtcNow)
        };

        foreach (string text in new[] { comparison.DisplayTimingAssessment, comparison.PerformanceAssessment, comparison.TimingSummary, comparison.TimingAssessment })
        {
            Assert.Contains("üres", text);
            Assert.DoesNotContain("%", text);
            Assert.DoesNotContain("×", text);
            Assert.DoesNotContain("kedvezőbbnek", text);
        }
    }

    private static QueryBenchmark Benchmark(double original = 100, double suggested = 1) => new(
        Enumerable.Range(1, 3).Select(i => new BenchmarkSample(i, i % 2 == 1, original, suggested)));
    private static RoutineCaseTestReport Case(int sqlNumber, long? original, long? suggested) =>
        new("Teszteset", new(ResultCheckStatus.MatchingRows, "Egyeznek", original, suggested), Benchmark(), "Mérés elkészült") { SqlNumber = sqlNumber };
    private static RoutineTestReport Report(params RoutineCaseTestReport[] cases) => new("request", cases, DateTimeOffset.UtcNow, "test", "Elkészült");
}
