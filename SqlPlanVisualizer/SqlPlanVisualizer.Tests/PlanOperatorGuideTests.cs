using SqlPlanVisualizer.Core.Visualization;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class PlanOperatorGuideTests
{
    [Theory]
    [InlineData("BitmapAnd")]
    [InlineData("BitmapOr")]
    [InlineData("Parallel Seq Scan")]
    [InlineData("Limit")]
    [InlineData("Unique")]
    [InlineData("Incremental Sort")]
    [InlineData("Nested Loop")]
    [InlineData("Index Scan")]
    [InlineData("Bitmap Heap Scan")]
    [InlineData("Bitmap Index Scan")]
    public void ScreenshotOperatorKindsHaveACompleteBriefGuide(string type)
    {
        var guide = PlanOperatorGuide.For(type);
        Assert.False(string.IsNullOrWhiteSpace(guide.What));
        Assert.False(string.IsNullOrWhiteSpace(guide.WhenGood));
        Assert.False(string.IsNullOrWhiteSpace(guide.WhenSlow));
        Assert.DoesNotContain("még nincs", guide.What);
        Assert.DoesNotContain("még nincs", PlanOperatorGuide.Describe(type));
    }

    [Fact]
    public void ParallelLabelUsesTheSameOperatorMeaningWithoutClaimingAFasterRun()
    {
        Assert.Equal(PlanOperatorGuide.For("Seq Scan"), PlanOperatorGuide.For("Parallel Seq Scan"));
        Assert.Equal(PlanOperatorGuide.For("Bitmap Heap Scan"), PlanOperatorGuide.For("Parallel Bitmap Heap Scan"));
        Assert.Contains("még nincs", PlanOperatorGuide.For("Future Operator").What);
        Assert.Contains("még nincs", PlanOperatorGuide.Describe("Future Operator"));
        Assert.Equal(PlanOperatorGuide.Describe("Seq Scan"), PlanOperatorGuide.Describe("Parallel Seq Scan"));
    }

    [Fact]
    public void BitmapRowHelpDoesNotPresentInstrumentationZeroAsAnEmptyResult()
    {
        foreach (var type in new[] { "BitmapAnd", "BitmapOr" })
        {
            Assert.Contains("0 mért sort", PlanOperatorGuide.RowMeaning(type));
            Assert.Contains("akkor is, ha vannak találatok", PlanOperatorGuide.RowMeaning(type));
        }
        Assert.Contains("lehetséges sorhelyek", PlanOperatorGuide.RowMeaning("Bitmap Index Scan"));
        Assert.Contains("egy végrehajtás átlaga", PlanOperatorGuide.RowMeaning("Seq Scan"));
    }
}
