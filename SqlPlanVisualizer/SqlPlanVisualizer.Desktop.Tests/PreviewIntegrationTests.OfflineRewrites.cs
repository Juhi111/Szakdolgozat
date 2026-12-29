using SqlPlanVisualizer.Desktop.ViewModels;
using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OfflineRewriteUsesOnlySelectedStatementAndNeverStartsDatabaseOperations(bool connected)
    {
        var preparation = new Preparation();
        using var f = await Fixture.CreateAsync(autosave: true, sqlPreparation: preparation);
        if (!connected) { f.Session.Clear(); f.Vm.RefreshConnectionStatus(); }
        Screen? destination = null;
        f.Vm.NavigationRequested += value => destination = value;
        await f.Vm.Offline.LoadJsonAsync("plan.json");
        const string selected = "SELECT product_id FROM products WHERE product_id IN (77);";
        f.Reader.Text = Sql + "\n" + selected;
        await f.Vm.Offline.LoadSqlAsync("queries.sql");
        f.Vm.Offline.SelectedStatement = f.Vm.Offline.Statements[1];
        f.Vm.Offline.PairConfirmed = true;

        await f.Vm.Offline.AnalyzeAsync();

        var card = Assert.Single(f.Vm.SuggestionCards);
        Assert.True(card.IsOffline);
        Assert.False(card.SupportsMeasurement);
        Assert.False(card.CanMeasure);
        Assert.False(card.HasMeasurement);
        Assert.Contains("products", card.Suggestion.OriginalSql);
        Assert.DoesNotContain("orders", card.Suggestion.OriginalSql);
        Assert.Contains("77", card.Suggestion.SuggestedSql);
        Assert.Equal("SINGLETON_IN_REWRITE", card.Suggestion.RuleId);
        Assert.Contains("nem ellenőrizhető", card.MeasurementStatus);
        Assert.Equal(Screen.Suggestions, destination);
        Assert.True(f.Vm.Plans.IsOfflineFile);
        Assert.Equal(Sql, f.Vm.SqlText);
        var saved = Assert.Single(await f.SavedAsync()).Entry;
        Assert.Equal(2, saved.StatementIndex);
        Assert.Null(saved.Comparison);
        // A kapcsolatváltás sem változtatja az offline kártyát mérhetővé.
        f.Session.Set(new() { Database = "other", Username = "tester" }, "");
        f.Vm.RefreshConnectionStatus();
        Assert.Same(card, Assert.Single(f.Vm.SuggestionCards));
        Assert.False(card.CanMeasure);
        Assert.Contains("nem ellenőrizhető", card.MeasurementStatus);
        await ExecuteAsync(card.MeasureCommand);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, preparation.Calls);
        Assert.Equal(0, f.Workflow.EnrichmentCalls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);

        f.Vm.Offline.ClearSql();
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.False(f.Vm.Plans.HasPlan);
        await f.Vm.Offline.AnalyzeAsync();
        Assert.True(f.Vm.Plans.IsOfflineFile);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Equal(Screen.Plans, destination);
    }

    [Fact]
    public async Task OfflineDoesNotGuessKeyOrNullMetadataAndClearsPreviousLiveCards()
    {
        using var f = await Fixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        Assert.False(Assert.Single(f.Vm.SuggestionCards).IsOffline);
        await f.Vm.Offline.LoadJsonAsync("plan.json");
        f.Reader.Text = "SELECT c.customer_id FROM customers c WHERE c.customer_id NOT IN (SELECT o.customer_id FROM orders o);";
        await f.Vm.Offline.LoadSqlAsync("query.sql");
        f.Vm.Offline.PairConfirmed = true;
        await f.Vm.Offline.AnalyzeAsync();

        Assert.Empty(f.Vm.SuggestionCards);
        Assert.True(f.Vm.Plans.IsOfflineFile);
        Assert.Contains("nem készült SQL-átírási javaslat", f.Vm.StatusMessage);
        Assert.Equal(0, f.Workflow.EnrichmentCalls);

        await ExecuteAsync(f.Vm.OptimizeCommand);
        var live = Assert.Single(f.Vm.SuggestionCards);
        Assert.False(live.IsOffline);
        Assert.True(live.CanMeasure);
    }

    [Fact]
    public async Task OpeningHistoryClearsOfflineSuggestionsWithoutChangingEditor()
    {
        using var f = await Fixture.CreateAsync();
        await f.Vm.Offline.LoadJsonAsync("plan.json");
        f.Reader.Text = Sql;
        await f.Vm.Offline.LoadSqlAsync("query.sql");
        f.Vm.Offline.PairConfirmed = true;
        await f.Vm.Offline.AnalyzeAsync();
        Assert.True(Assert.Single(f.Vm.SuggestionCards).IsOffline);

        f.Vm.OpenHistory(Snapshot());

        Assert.Empty(f.Vm.SuggestionCards);
        Assert.True(f.Vm.Plans.IsHistory);
        Assert.Equal(Sql, f.Vm.SqlText);
    }
}
