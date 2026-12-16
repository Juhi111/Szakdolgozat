using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using SqlPlanVisualizer.Core.Models;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    [Fact]
    public async Task EmptyResultsKeepMeasuredTimesButDoNotAdvertiseSpeedup()
    {
        using var fixture = await Fixture.CreateAsync();
        await ExecuteAsync(fixture.Vm.OptimizeCommand);
        var card = Assert.Single(fixture.Vm.SuggestionCards);
        fixture.Measurement.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var measuring = ExecuteAsync(card.MeasureCommand);
        await fixture.Measurement.Entered.Task;
        var measured = fixture.Measurement.Last!;
        fixture.Measurement.Reply.SetResult(measured with
        {
            Execution = measured.Execution! with { ResultCheck = new(ResultCheckStatus.MatchingRows, "Mindkettő üres", 0, 0) }
        });
        await measuring;
        Assert.Contains("üres", card.VerificationSummary.ToLowerInvariant());
        Assert.Contains("Üres", card.TimeChange);
        Assert.DoesNotContain("%", card.TimeChange);
        Assert.DoesNotContain("%", card.TimingSummary);
        Assert.DoesNotContain("%", card.Comparison!.DisplayTimingAssessment);
        Assert.Contains("ms", card.OriginalTime);
        Assert.Contains("ms", card.SuggestedTime);
    }
}
