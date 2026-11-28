using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public class ReportWordingTests
{
    [Fact]
    public void SubMillisecondMeasurement_ShowsAbsoluteDifferenceAndScale()
    {
        var benchmark = new QueryBenchmark(Enumerable.Range(1, 5).Select(i => new BenchmarkSample(i, i % 2 == 1, .307, .205)));
        string message = benchmark.Assess(new(ResultCheckStatus.MatchingRows, "Egyeznek", 697, 697));
        Assert.Contains((.102).ToString("N3") + " ms", message);
        Assert.Contains("egy ezredmásodpercnél rövidebb", message);
    }

    [Fact]
    public void Statistics_ExplainsNegativeDistinctEstimateAndDoesNotRoundSmallNullFractionToZero()
    {
        var statistics = new ColumnStatisticsMetadata("occurred_at", false, .0004992511, -.9990015, 8, .99952847);
        Assert.Contains("0,050%", statistics.Description);
        Assert.Contains("99,900% a sorok számához képest", statistics.Description);
        Assert.DoesNotContain("ColumnStatisticsMetadata", statistics.ToString());
    }
}
