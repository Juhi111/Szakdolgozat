using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RewriteMeasurementLimitsTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    public void OuterDeadlinesAllowVerificationWarmupsEveryPairAndPreparation(int pairs)
    {
        var limits = RewriteMeasurementLimits.Default;
        // Az összhatár nem vághatja el a külön-külön még megengedett parancsokat.
        var allCommands = TimeSpan.FromSeconds(2 * RewriteMeasurementLimits.MetadataCommandTimeoutSeconds
            + limits.ResultCheckCommandTimeoutSeconds + (2 + 2 * pairs) * limits.PlanCommandTimeoutSeconds);
        var execution = limits.ExecutionTimeout(pairs);

        Assert.Equal(120_000, limits.ResultCheckTimeoutMilliseconds);
        Assert.Equal(60_000, limits.PlanTimeoutMilliseconds);
        Assert.True(execution > allCommands);
        Assert.True(limits.QuickWorkflowTimeout(pairs) > execution);
        Assert.True(limits.StepWorkflowTimeout(pairs, 3) > execution * 3);
        Assert.True(limits.StepWorkflowTimeout(pairs, 3) > limits.StepWorkflowTimeout(pairs, 2));
    }

    [Theory]
    [InlineData(120_000, 60_000)]
    [InlineData(250, 50)]
    public void ClientTimeoutAllowsTheServerToReportCancellation(int comparisonMilliseconds, int planMilliseconds)
    {
        var limits = new RewriteMeasurementLimits(comparisonMilliseconds, planMilliseconds);

        Assert.True(limits.ResultCheckCommandTimeoutSeconds * 1000 >= comparisonMilliseconds + 5000);
        Assert.True(limits.PlanCommandTimeoutSeconds * 1000 >= planMilliseconds + 5000);
        Assert.True(RewriteMeasurementLimits.MetadataCommandTimeoutSeconds * 1000 >= RewriteMeasurementLimits.MetadataTimeoutMilliseconds + 5000);
        Assert.True(limits.ExecutionTimeout(5) > limits.ExecutionTimeout(3));
    }
}
