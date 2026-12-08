using SqlPlanVisualizer.Core.Models;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    [Theory]
    [InlineData("live", false)]
    [InlineData("live", true)]
    [InlineData("history", true)]
    [InlineData("offline", true)]
    public async Task SuccessfulFileLoadStartsAnEmptyAnalysisEvenWhenTheSqlTextIsUnchanged(string displayedSource, bool sameSql)
    {
        using var f = await Fixture.CreateAsync(autosave: true);
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        await ExecuteAsync(card.MeasureCommand);
        Assert.True(card.HasMeasurement);
        if (displayedSource == "history") f.Vm.OpenHistory(Snapshot());
        if (displayedSource == "offline")
        {
            f.Reader.Text = PlanJson;
            await f.Vm.Offline.LoadJsonAsync("prior-plan.json");
            await f.Vm.Offline.AnalyzeAsync();
        }
        Assert.True(f.Vm.Plans.HasPlan);
        var savedIds = (await f.SavedAsync()).Select(entry => entry.Entry.Id).OrderBy(id => id).ToArray();
        int sqlCalls = f.Workflow.SqlCalls, measurements = f.Measurement.Calls;
        f.Reader.Text = sameSql ? Sql : "SELECT 99 AS new_input;";

        await f.Vm.LoadSqlAsync("new-input.sql");

        Assert.Equal(f.Reader.Text, f.Vm.SqlText);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Empty(f.Vm.RewriteSuggestions);
        Assert.Null(f.Vm.Experimental);
        Assert.False(f.Vm.Plans.HasPlan);
        Assert.Empty(f.Vm.Diagnostics.Items);
        Assert.Null(f.Vm.CaptureCurrent(true));
        Assert.Equal(0, f.Vm.SelectedTabIndex);
        Assert.Equal(0, f.Vm.InputSourceTabIndex);
        Assert.Equal(sqlCalls, f.Workflow.SqlCalls);
        Assert.Equal(measurements, f.Measurement.Calls);
        Assert.Equal(savedIds, (await f.SavedAsync()).Select(entry => entry.Entry.Id).OrderBy(id => id).ToArray());
    }

    [Fact]
    public async Task EmptyFileDoesNotReplaceTheCurrentSqlOrClearItsMeasurement()
    {
        using var f = await Fixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        await ExecuteAsync(card.MeasureCommand);
        var plan = f.Vm.Plans.Original;
        f.Reader.Text = " \n\t";

        await f.Vm.LoadSqlAsync("empty.sql");

        Assert.Equal(Sql, f.Vm.SqlText);
        Assert.Same(card, Assert.Single(f.Vm.SuggestionCards));
        Assert.True(card.HasMeasurement);
        Assert.Same(plan, f.Vm.Plans.Original);
        Assert.Contains("üres", f.Vm.StatusMessage);
    }

    [Fact]
    public async Task ReloadingTheSameSqlDuringMeasurementDiscardsItsLateResultAndDoesNotRedirect()
    {
        using var f = await Fixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        f.Measurement.Reply = DeferredMeasurement();
        var running = ExecuteAsync(card.MeasureCommand);
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        f.Reader.Text = Sql;

        await f.Vm.LoadSqlAsync("same-input.sql");
        string loadedStatus = f.Vm.StatusMessage;
        Assert.True(f.Measurement.Cancellation.IsCancellationRequested);
        f.Measurement.Reply.SetResult(f.Measurement.Last!); // The fake deliberately ignores cancellation.
        await running;

        Assert.False(card.HasMeasurement);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.False(f.Vm.Plans.HasPlan);
        Assert.Null(f.Vm.CaptureCurrent(true));
        Assert.Equal(0, f.Vm.SelectedTabIndex);
        Assert.Equal(loadedStatus, f.Vm.StatusMessage);
    }

    [Fact]
    public async Task ManualMeasurementSelectsResultsOnlyAfterItCompletes()
    {
        using var f = await Fixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        Assert.Equal(3, f.Vm.SelectedTabIndex);
        f.Measurement.Reply = DeferredMeasurement();
        var running = ExecuteAsync(card.MeasureCommand);
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(3, f.Vm.SelectedTabIndex);

        f.Measurement.Reply.SetResult(f.Measurement.Last!);
        await running;

        Assert.Equal(1, f.Vm.SelectedTabIndex);
        Assert.True(card.HasMeasurement);
        Assert.True(f.Vm.Plans.HasComparison);
        Assert.Equal(1, f.Measurement.Calls);
    }

    [Fact]
    public async Task ManualMeasurementDoesNotOverrideNavigationChosenWhileItWasRunning()
    {
        using var f = await Fixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        f.Measurement.Reply = DeferredMeasurement();
        var running = ExecuteAsync(card.MeasureCommand);
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        f.Vm.SelectedTabIndex = 5;

        f.Measurement.Reply.SetResult(f.Measurement.Last!);
        await running;

        Assert.Equal(5, f.Vm.SelectedTabIndex);
        Assert.True(card.HasMeasurement);
        Assert.True(f.Vm.Plans.HasComparison);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledManualMeasurementDoesNotOpenResults(bool cancel)
    {
        using var f = await Fixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        f.Measurement.Reply = DeferredMeasurement();
        var running = ExecuteAsync(card.MeasureCommand);
        await f.Measurement.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (cancel)
        {
            await ExecuteAsync(card.CancelCommand);
            f.Measurement.Reply.SetResult(f.Measurement.Last!);
        }
        else f.Measurement.Reply.SetException(new InvalidOperationException("Test measurement failure."));
        await running;

        Assert.Equal(3, f.Vm.SelectedTabIndex);
        Assert.False(card.HasMeasurement);
        Assert.False(f.Vm.Plans.HasComparison);
    }

    [Fact]
    public async Task OpeningBatchMeasuredPlansNavigatesWithoutMeasuringAgainWhileBackgroundPublicationStaysPut()
    {
        using var f = await Fixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        await ExecuteAsync(Assert.Single(f.Vm.SuggestionCards).MeasureCommand);
        var comparison = f.Measurement.Last!;
        int measurements = f.Measurement.Calls, sqlCalls = f.Workflow.SqlCalls;
        f.Vm.SelectedTabIndex = 7;

        Assert.NotNull(f.Vm.RoutineBatch.ShowComparison);
        f.Vm.RoutineBatch.ShowComparison(comparison);
        Assert.Equal(7, f.Vm.SelectedTabIndex);
        Assert.True(f.Vm.Plans.HasComparison);
        Assert.NotNull(f.Vm.RoutineBatch.OpenComparison);
        f.Vm.RoutineBatch.OpenComparison(comparison);

        Assert.Equal(2, f.Vm.SelectedTabIndex);
        Assert.True(f.Vm.Plans.HasComparison);
        Assert.Equal(measurements, f.Measurement.Calls);
        Assert.Equal(sqlCalls, f.Workflow.SqlCalls);
    }

    private static TaskCompletionSource<SqlRewriteComparison> DeferredMeasurement() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
