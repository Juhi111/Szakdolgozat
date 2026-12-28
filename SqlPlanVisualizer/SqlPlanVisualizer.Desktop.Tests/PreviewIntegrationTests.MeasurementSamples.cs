using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using SqlPlanVisualizer.Core.Models;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    [Fact]
    public async Task FasterSampleHighlightComparesEachPairAndExcludesZeroTimes()
    {
        using var fixture = await Fixture.CreateAsync();
        await ExecuteAsync(fixture.Vm.OptimizeCommand);
        var card = Assert.Single(fixture.Vm.SuggestionCards);
        Assert.Empty(card.MeasurementSamples);
        var changed = new List<string?>();
        card.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        fixture.Measurement.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var measuring = ExecuteAsync(card.MeasureCommand);
        await fixture.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var measured = fixture.Measurement.Last!;
        fixture.Measurement.Reply.SetResult(measured with
        {
            Execution = measured.Execution! with
            {
                Benchmark = new QueryBenchmark([
                    new(1, true, 10, 4),
                    new(2, false, 10, 10),
                    new(3, true, 10, 12),
                    new(4, false, 0, 0),
                    new(5, true, 10, 0),
                    new(6, false, 0, 1)])
            }
        });
        await measuring;
        Assert.Equal(new[] { true, false, false, false, false, false }, card.MeasurementSamples.Select(sample => sample.IsSuggestedFaster));
        Assert.Equal(measured.Execution!.Benchmark.Samples[0].OriginalMilliseconds, card.MeasurementSamples[0].OriginalMilliseconds);
        Assert.Equal(Enumerable.Range(1, 6), card.MeasurementSamples.Select(sample => sample.Round));
        Assert.Contains(nameof(card.MeasurementSamples), changed);
    }

    [Theory]
    [InlineData(ResultCheckStatus.MatchingRows, 1L, 1L, true)]
    [InlineData(ResultCheckStatus.MatchingRows, 0L, 0L, false)]
    [InlineData(ResultCheckStatus.MatchingRows, 1L, 2L, false)]
    [InlineData(ResultCheckStatus.MatchingRows, null, null, false)]
    [InlineData(ResultCheckStatus.Different, 1L, 1L, false)]
    [InlineData(ResultCheckStatus.Inconclusive, 1L, 1L, false)]
    [InlineData(ResultCheckStatus.NotChecked, 1L, 1L, false)]
    public async Task FasterSampleHighlightRequiresVerifiedNonemptyResults(ResultCheckStatus status, long? originalRows, long? suggestedRows, bool highlight)
    {
        using var fixture = await Fixture.CreateAsync();
        await ExecuteAsync(fixture.Vm.OptimizeCommand);
        var card = Assert.Single(fixture.Vm.SuggestionCards);
        fixture.Measurement.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var measuring = ExecuteAsync(card.MeasureCommand);
        await fixture.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var measured = fixture.Measurement.Last!;
        fixture.Measurement.Reply.SetResult(measured with
        {
            Execution = measured.Execution! with { ResultCheck = new(status, "", originalRows, suggestedRows) }
        });
        await measuring;
        Assert.All(card.MeasurementSamples, sample => Assert.Equal(highlight, sample.IsSuggestedFaster));
    }
}
