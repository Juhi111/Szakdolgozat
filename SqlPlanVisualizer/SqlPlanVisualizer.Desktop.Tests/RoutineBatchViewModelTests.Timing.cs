using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineCaseResultViewModelTests
{
    [Theory]
    [InlineData(0L)]
    [InlineData(2L)]
    public async Task CompletedComparisonWithInterruptedTimingShowsTheRightStageAndDisablesApply(long rows)
    {
        var f = new RoutineWorkspaceFixture();
        await f.Vm.LoadSelectedAsync(f.Catalog.Source, ["42"]);
        var item = Assert.Single(f.Vm.Items);
        f.Service.TestReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task running = f.Vm.TestItemAsync(item);
        var report = RoutineWorkflowFake.Result(Assert.Single(f.Service.Tests));
        const string message = "Az eredeti SELECT bemelegítése időkorlát miatt leállt.";
        report = report with { Cases = report.Cases.Select(result => result with
        {
            ResultCheck = new(ResultCheckStatus.MatchingRows, "Egyeznek.", rows, rows),
            Benchmark = null, Execution = null, Message = message
        }).ToArray() };
        f.Service.TestReply.SetResult(report);
        await running;

        Assert.Contains("Az eredmények egyeznek", item.ReportSummary);
        Assert.Contains("futásidőmérés nem fejeződött be", item.ReportSummary);
        var result = Assert.Single(item.TestResults);
        Assert.Equal(message, result.Message);
        Assert.False(result.HasPlans);
        Assert.Null(result.Benchmark);
        Assert.DoesNotContain("%", result.TimeChange);
        await RoutineWorkflowFake.ExecuteAsync(item.PreviewCommand);
        Assert.False(item.CanApply);
        await RoutineWorkflowFake.ExecuteAsync(item.ApplyCommand);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Theory]
    [InlineData(10, 6, 40, "rövidebb")]
    [InlineData(10, 16, 60, "hosszabb")]
    public void SeparatedDurationsShowTheSizeAndDirectionOfTheChange(double original, double suggested, double percent, string direction)
    {
        var result = Present(new QueryBenchmark([
            new(1, true, original - 1, suggested - 1),
            new(2, false, original, suggested),
            new(3, true, original + 1, suggested + 1)]));
        Assert.Contains($"{percent:N1}%", result.TimeChange);
        Assert.Contains(direction, result.TimeChange);
        Assert.DoesNotContain("SQL", result.TimeChange);
    }

    [Fact]
    public void OverlappingDurationsDoNotClaimAFasterSelectDespiteDifferentMedians()
    {
        var result = Present(new QueryBenchmark([
            new(1, true, 5, 4), new(2, false, 10, 6), new(3, true, 15, 12)]));
        Assert.Equal("A mérések alapján nincs egyértelmű különbség.", result.TimeChange);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(5, 0)]
    public void ZeroDurationDoesNotProduceAMisleadingPercentage(double original, double suggested)
    {
        var result = Present(new QueryBenchmark([
            new(1, true, original, suggested), new(2, false, original, suggested), new(3, true, original, suggested)]));
        Assert.Equal("A futásidők különbsége itt nem értékelhető.", result.TimeChange);
    }

    [Fact]
    public void MissingBenchmarkKeepsTheTestReasonWithoutInventingTiming()
    {
        var result = Present(null);
        Assert.Equal("A SELECT mérése nem fejeződött be.", result.Message);
        Assert.Equal("", result.TimeChange);
        Assert.Null(result.Benchmark);
    }

    [Fact]
    public void EmptyRowsKeepMeasuredDurationsButDoNotShowASpeedup()
    {
        var benchmark = new QueryBenchmark([new(1, true, 10, 1), new(2, false, 10, 1), new(3, true, 10, 1)]);
        var result = new RoutineCaseResultViewModel(new RoutineCaseTestReport("Üres", new(ResultCheckStatus.MatchingRows, "Üres.", 0, 0), benchmark, "Mindkét eredmény üres."));
        Assert.Same(benchmark, result.Benchmark);
        Assert.DoesNotContain("%", result.TimeChange);
        Assert.DoesNotContain("rövidebb", result.TimeChange);
        Assert.Contains("Üres", result.TimeChange);
    }

    private static RoutineCaseResultViewModel Present(QueryBenchmark? benchmark) => new(new RoutineCaseTestReport(
        "Próba", new(ResultCheckStatus.MatchingRows, "Eredményellenőrzés."), benchmark,
        benchmark is null ? "A SELECT mérése nem fejeződött be." : "A SELECT-ek eredménye megegyezik.", benchmark is not null));
}
