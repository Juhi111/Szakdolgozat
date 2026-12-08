using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views.OptimizationPreview;
using SqlPlanVisualizer.Desktop.Views;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class QuickOptimizationTests
{
    private const string SingletonSql = "SELECT customer_id FROM orders WHERE customer_id IN (42);";

    [Fact]
    public async Task CompletedAnalysisNotifiesBindingsAndOpensSuggestedSql()
    {
        var vm = CreateViewModel();
        vm.SqlText = SingletonSql;
        bool publishedSuggestions = false;
        bool publishedVisibility = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.RewriteSuggestions) && vm.RewriteSuggestions.Count > 0)
                publishedSuggestions = true;
            if (e.PropertyName == nameof(vm.HasRewriteSuggestions) && vm.HasRewriteSuggestions)
                publishedVisibility = true;
        };

        await ExecuteAsync(vm.OptimizeCommand);

        var suggestion = Assert.Single(vm.RewriteSuggestions);
        Assert.Contains("customer_id = 42", suggestion.SuggestedSql);
        Assert.True(publishedSuggestions);
        Assert.True(publishedVisibility);
        Assert.Equal(3, vm.SelectedTabIndex);
        Assert.Contains("Eredményellenőrzés és mérés még nem történt", vm.StatusMessage);
    }

    [Theory]
    [InlineData("SELECT 1;", "nem készült átírási javaslat", 3)]
    [InlineData("SELECT FROM;", "nem dolgozható fel", 0)]
    [InlineData("SELECT 1; SELECT 2;", "egyetlen SQL-utasítást", 0)]
    [InlineData("UPDATE orders SET customer_id = 42;", "SELECT lekérdezésekhez", 0)]
    [InlineData("", "Először adj meg", 0)]
    public async Task EditedSqlClearsPreviousCardsAndReportsCurrentOutcome(string sql, string message, int tab)
    {
        var vm = CreateViewModel();
        vm.SqlText = SingletonSql;
        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Single(vm.RewriteSuggestions);

        vm.SqlText = sql;
        Assert.False(vm.HasRewriteSuggestions);
        Assert.Empty(vm.RewriteSuggestions);
        Assert.Equal(0, vm.SelectedTabIndex);
        Assert.DoesNotContain("Az elemzés elkészült", vm.StatusMessage);

        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Empty(vm.RewriteSuggestions);
        Assert.False(vm.HasRewriteSuggestions);
        Assert.Equal(tab, vm.SelectedTabIndex);
        Assert.Contains(message, vm.StatusMessage);
    }

    [Fact]
    public async Task SqlChangedDuringAnalysisDoesNotPublishOldResultsOrSwitchTabs()
    {
        var workflow = new DeferredWorkflow(CreateWorkflow());
        var vm = CreateViewModel(workflow);
        vm.SqlText = SingletonSql;
        Task completion = ExecuteAsync(vm.OptimizeCommand);
        vm.SqlText = "SELECT 1;";
        workflow.Continue.SetResult();

        await completion;

        Assert.Empty(vm.RewriteSuggestions);
        Assert.False(vm.HasRewriteSuggestions);
        Assert.Equal(0, vm.SelectedTabIndex);
        Assert.Contains("közben megváltozott", vm.StatusMessage);
    }

    [Fact]
    public Task WindowRendersRealSuggestionsAndInvalidatesThemWhenEditorChanges() => OnStaAsync(async () =>
    {
        var vm = CreateViewModel();
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            var tabs = (TabControl)window.FindName("ScreenTabs");
            var suggestions = (ItemsControl)window.FindName("SuggestedSqlList");
            var status = (TextBlock)window.FindName("SuggestedSqlStatus");
            tabs.SelectedIndex = 3;
            Layout(window);
            Assert.Empty(suggestions.Items);
            Assert.Equal(Visibility.Collapsed, suggestions.Visibility);
            Assert.Equal(vm.StatusMessage, status.Text);
            Assert.Contains("SQL és rutin", status.Text);

            vm.SqlText = SingletonSql;
            Layout(window);
            await ExecuteAsync(vm.OptimizeCommand);
            Layout(window);

            var suggestion = Assert.Single(vm.RewriteSuggestions);
            Assert.Equal(3, tabs.SelectedIndex);
            Assert.Equal(Visibility.Visible, suggestions.Visibility);
            Assert.Same(suggestion, Assert.Single(suggestions.Items.Cast<QuickOptimizationSuggestionViewModel>()).Suggestion);
            Assert.Contains(Descendants(suggestions).OfType<TextBox>(), t => t.IsReadOnly && t.Text == SqlDisplayFormatter.Format(suggestion.SuggestedSql));
            Assert.Contains(Descendants(suggestions).OfType<TextBlock>(), t => t.Text == suggestion.BriefExplanation);
            var original = Assert.Single(Descendants(suggestions).OfType<Expander>());
            Assert.Equal("Eredeti SQL és rövid tudnivalók", original.Header);
            Assert.False(original.IsExpanded);
            original.IsExpanded = true;
            Layout(window);
            Assert.Contains(Descendants(suggestions).OfType<TextBlock>(), t => t.Text == suggestion.UserCheck);
            Assert.DoesNotContain(Descendants(suggestions).OfType<TextBlock>(), t => t.Text == suggestion.Preconditions);
            Assert.Contains(Descendants(suggestions).OfType<TextBox>(), t => t.Text == suggestion.OriginalSql);
            Assert.Equal(vm.StatusMessage, status.Text);
            Assert.DoesNotContain(Descendants((DependencyObject)window.Content).OfType<TextBlock>(), t => t.Text is "840 ms" or "12 ms" or "98,6%");

            tabs.SelectedIndex = 0;
            Layout(window);
            var editor = Descendants((DependencyObject)window.Content).OfType<TextBox>().Single(t => !t.IsReadOnly);
            editor.Text = "SELECT 1;";
            Assert.Equal("SELECT 1;", vm.SqlText);
            Assert.Empty(vm.RewriteSuggestions);
            tabs.SelectedIndex = 3;
            Layout(window);
            Assert.Empty(suggestions.Items);
            Assert.Equal(Visibility.Collapsed, suggestions.Visibility);
            Assert.Contains("SQL megváltozott", status.Text);

            tabs.SelectedIndex = 4;
            Layout(window);
            var details = (ItemsControl)window.FindName("SuggestionDetailsList");
            Assert.Empty(details.Items);
            Assert.Equal(Visibility.Collapsed, details.Visibility);
            await ExecuteAsync(vm.OptimizeCommand);
            Layout(window);
            Assert.Equal(3, tabs.SelectedIndex);
            Assert.Contains("nem készült átírási javaslat", status.Text);
            Assert.Empty(suggestions.Items);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 3)]
    public Task MeasurementUsesSelectedPairCountAndKeepsResultsPerCard(bool quick, int pairs) => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var vm = CreateViewModel(measurement: measurement);
        vm.QuickMeasurement = quick;
        vm.SqlText = "SELECT DISTINCT customer_id FROM orders WHERE customer_id IN (42);";
        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Equal(2, vm.SuggestionCards.Count);
        var first = vm.SuggestionCards[0];
        var second = vm.SuggestionCards[1];

        var running = ExecuteAsync(first.MeasureCommand);
        Assert.True(vm.IsMeasuring);
        Assert.False(vm.CanStartAnalysis);
        Assert.All(vm.SuggestionCards, c => Assert.False(c.CanMeasure));
        await ExecuteAsync(second.MeasureCommand);
        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Equal(1, measurement.Calls);
        Assert.Equal(pairs, measurement.Pairs);
        vm.QuickMeasurement = !quick;
        Assert.Equal(quick, vm.QuickMeasurement);
        measurement.Response.SetResult(Comparison(first.Suggestion));
        await running;

        Assert.True(first.HasMeasurement);
        Assert.False(second.HasMeasurement);
        Assert.Contains("megegyeztek", first.VerificationSummary);
        Assert.Contains("rövidebb", first.TimeChange);
        Assert.False(vm.IsMeasuring);
        Assert.All(vm.SuggestionCards, c => Assert.True(c.CanMeasure));
        measurement.Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        running = ExecuteAsync(second.MeasureCommand);
        measurement.Response.SetResult(Comparison(second.Suggestion, ResultCheckStatus.Different));
        await running;
        Assert.True(first.HasMeasurement);
        Assert.True(second.HasMeasurement);
        Assert.Contains("eltérnek", second.VerificationSummary);
        Assert.Contains("eltértek", second.Comparison!.PerformanceAssessment);
    });

    [Theory]
    [InlineData(ResultCheckStatus.MatchingRows, false, "megegyeztek")]
    [InlineData(ResultCheckStatus.MatchingRows, true, "üres")]
    [InlineData(ResultCheckStatus.Inconclusive, false, "nem adott biztos")]
    [InlineData(ResultCheckStatus.Different, false, "eltérnek")]
    public Task MeasurementDisplaysVerificationOutcome(ResultCheckStatus status, bool empty, string expected) => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var vm = CreateViewModel(measurement: measurement);
        vm.SqlText = SingletonSql;
        await ExecuteAsync(vm.OptimizeCommand);
        var card = Assert.Single(vm.SuggestionCards);
        var running = ExecuteAsync(card.MeasureCommand);
        measurement.Response.SetResult(Comparison(card.Suggestion, status, empty));
        await running;
        Assert.Contains(expected, card.VerificationSummary);
        Assert.True(card.HasMeasurement);
    });

    [Fact]
    public Task CancelledMeasurementDiscardsLateResultAndProgressAndCanBeRetried() => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var vm = CreateViewModel(measurement: measurement);
        vm.SqlText = SingletonSql;
        await ExecuteAsync(vm.OptimizeCommand);
        var card = Assert.Single(vm.SuggestionCards);
        var running = ExecuteAsync(card.MeasureCommand);
        measurement.Progress!.Report("Mérési kör 1/5");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal("Mérési kör 1/5", card.MeasurementStatus);
        var oldProgress = measurement.Progress;

        await ExecuteAsync(card.CancelCommand);
        Assert.True(measurement.Token.IsCancellationRequested);
        Assert.False(card.CanCancel);
        Assert.False(card.CanMeasure);
        measurement.Response.SetResult(Comparison(card.Suggestion)); // The fake deliberately ignores cancellation.
        await running;
        Assert.False(card.HasMeasurement);
        Assert.Contains("megszakítva", card.MeasurementStatus);
        Assert.True(card.CanMeasure);

        measurement.Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        running = ExecuteAsync(card.MeasureCommand);
        string currentStatus = card.MeasurementStatus;
        oldProgress.Report("Elavult folyamatjelzés");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Equal(currentStatus, card.MeasurementStatus);
        measurement.Response.SetResult(Comparison(card.Suggestion));
        await running;
        Assert.True(card.HasMeasurement);
    });

    [Fact]
    public Task EditingSqlCancelsMeasurementAndDiscardsOldCards() => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var vm = CreateViewModel(measurement: measurement);
        vm.SqlText = SingletonSql;
        await ExecuteAsync(vm.OptimizeCommand);
        var card = Assert.Single(vm.SuggestionCards);
        var running = ExecuteAsync(card.MeasureCommand);
        vm.SqlText = "SELECT 1;";
        string status = vm.StatusMessage;
        Assert.True(measurement.Token.IsCancellationRequested);
        Assert.Empty(vm.SuggestionCards);
        measurement.Response.SetResult(Comparison(card.Suggestion));
        await running;
        Assert.False(card.HasMeasurement);
        Assert.Empty(vm.SuggestionCards);
        Assert.Equal(status, vm.StatusMessage);
        Assert.Equal(0, vm.SelectedTabIndex);
        Assert.True(vm.CanStartAnalysis);
    });

    [Fact]
    public Task ConnectionRefreshOnlyInvalidatesWhenSessionChangesAndBlocksLateResults() => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var session = CreateSession();
        var vm = CreateViewModel(measurement: measurement, session: session);
        vm.SqlText = SingletonSql;
        await ExecuteAsync(vm.OptimizeCommand);
        var card = Assert.Single(vm.SuggestionCards);
        var running = ExecuteAsync(card.MeasureCommand);
        measurement.Response.SetResult(Comparison(card.Suggestion));
        await running;
        vm.RefreshConnectionStatus(); // Opening and cancelling the dialog keeps the result.
        Assert.True(card.HasMeasurement);

        session.Set(new DatabaseConnectionOptions { Database = "other", Username = "tester" }, "other-password");
        vm.RefreshConnectionStatus();
        Assert.False(card.HasMeasurement);
        Assert.Contains("kapcsolat megváltozott", card.MeasurementStatus);
        measurement.Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        running = ExecuteAsync(card.MeasureCommand);
        Assert.Equal("other", measurement.Options!.Database);
        session.Clear(); // Even before a UI refresh, an old connection's result cannot be published.
        measurement.Response.SetResult(Comparison(card.Suggestion));
        await running;
        Assert.False(card.HasMeasurement);
        Assert.False(card.CanMeasure);
        await ExecuteAsync(card.MeasureCommand);
        Assert.Equal(2, measurement.Calls);
    });

    [Fact]
    public Task FailedPreconditionShowsReasonAndAllowsRetry() => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var vm = CreateViewModel(measurement: measurement);
        vm.SqlText = SingletonSql;
        await ExecuteAsync(vm.OptimizeCommand);
        var card = Assert.Single(vm.SuggestionCards);
        var running = ExecuteAsync(card.MeasureCommand);
        measurement.Response.SetException(new RewriteMetadataException(new(MetadataCheckStatus.Failed, "A típusfeltétel nem teljesül.")));
        await running;
        Assert.Contains("típusfeltétel nem teljesül", card.MeasurementStatus);
        Assert.False(card.HasMeasurement);
        Assert.True(card.CanMeasure);
        measurement.Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        running = ExecuteAsync(card.MeasureCommand);
        measurement.Response.SetResult(Comparison(card.Suggestion));
        await running;
        Assert.True(card.HasMeasurement);
    });

    [Fact]
    public Task WindowSeparatesSummarySqlAndMeasurementDetailsWithoutRunningOnTabChanges() => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var vm = CreateViewModel(measurement: measurement);
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            vm.SqlText = SingletonSql;
            await ExecuteAsync(vm.OptimizeCommand);
            Layout(window);
            var tabs = (TabControl)window.FindName("ScreenTabs");
            Assert.Equal(3, tabs.SelectedIndex);
            tabs.SelectedIndex = 1;
            Layout(window);
            Assert.Equal(0, measurement.Calls);
            var cards = (ItemsControl)window.FindName("RewriteSuggestionsList");
            var card = Assert.Single(vm.SuggestionCards);
            var measureButton = Descendants(cards).OfType<Button>().Single(b => Equals(b.Content, "Ellenőrzés és mérés"));
            var cancelButton = Descendants(cards).OfType<Button>().Single(b => Equals(b.Content, "Megszakítás"));
            Assert.Same(card.MeasureCommand, measureButton.Command);
            Assert.Same(card.CancelCommand, cancelButton.Command);
            Assert.True(measureButton.IsEnabled);
            Assert.Equal(Visibility.Collapsed, cancelButton.Visibility);
            var running = ExecuteAsync(measureButton.Command);
            measurement.Progress!.Report("Mérési kör 2/5");
            Layout(window);
            Assert.False(measureButton.IsEnabled);
            Assert.Equal(Visibility.Visible, cancelButton.Visibility);
            Assert.Contains(Descendants(cards).OfType<TextBlock>(), t => t.Text == "Mérési kör 2/5");
            measurement.Response.SetResult(Comparison(card.Suggestion));
            await running;
            Layout(window);
            Assert.True(measureButton.IsEnabled);
            Assert.Equal(Visibility.Collapsed, cancelButton.Visibility);
            var texts = Descendants(cards).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains(card.OriginalTime, texts);
            Assert.Contains(card.SuggestedTime, texts);
            Assert.Contains(card.TimeChange, texts);
            Assert.Contains(card.VerificationSummary, texts);
            Assert.Contains(card.TimingSummary, texts);
            Assert.DoesNotContain(card.Comparison!.PerformanceAssessment, texts);
            Assert.Equal($"A javasolt változat futási ideje ebben a mérésben {100.0 * 6 / 11:N1}%-kal csökkent.", card.TimingSummary);
            var summary = Descendants(cards).OfType<TextBlock>().Single(t => t.Text == card.TimingSummary);
            Assert.Equal(TextWrapping.Wrap, summary.TextWrapping);
            Assert.Empty(Descendants(cards).OfType<TextBox>());
            Assert.Empty(Descendants(cards).OfType<Expander>());
            Assert.Empty(Descendants(cards).OfType<PlanComparisonView>());
            SaveSnapshot(window, "results-summary");

            tabs.SelectedIndex = 3;
            Layout(window);
            var suggestions = (ItemsControl)window.FindName("SuggestedSqlList");
            var sqlBox = Descendants(suggestions).OfType<TextBox>().Single(t => t.IsReadOnly && t.Text == SqlDisplayFormatter.Format(card.Suggestion.SuggestedSql));
            Assert.Contains("\nWHERE", sqlBox.Text.Replace("\r\n", "\n"));
            Assert.Equal(SqlDisplayFormatter.Format(card.Suggestion.SuggestedSql), sqlBox.Text);
            Assert.Contains(Descendants(suggestions).OfType<TextBlock>(), t => t.Text == card.Suggestion.BriefExplanation);
            Assert.Empty(Descendants(suggestions).OfType<PlanComparisonView>());
            SaveSnapshot(window, "suggested-sql");

            tabs.SelectedIndex = 4;
            Layout(window);
            var details = (ItemsControl)window.FindName("SuggestionDetailsList");
            Assert.Same(card, Assert.Single(details.Items.Cast<QuickOptimizationSuggestionViewModel>()));
            var detailTexts = Descendants(details).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.All(card.Suggestion.ExplanationSteps, step => { Assert.Contains(step.Change, detailTexts); Assert.Contains(step.Reason, detailTexts); });
            Assert.DoesNotContain(card.Comparison.MetadataCheck.Description, detailTexts);
            Assert.DoesNotContain(card.Comparison.BenchmarkMethod, detailTexts);
            Assert.All(Descendants(details).OfType<Expander>(), expander => Assert.False(expander.IsExpanded));
            SaveSnapshot(window, "rewrite-explanations");
            var measurementDetails = Descendants(details).OfType<Expander>().Single(e => Equals(e.Header, "Mérési adatok"));
            measurementDetails.IsExpanded = true;
            Layout(window);
            detailTexts = Descendants(details).OfType<TextBlock>().Select(t => t.Text).ToArray();
            Assert.Contains(card.VerificationSummary, detailTexts);
            Assert.Contains(card.Comparison.DisplayTimingAssessment, detailTexts);
            var sampleGrid = Assert.Single(Descendants(details).OfType<DataGrid>());
            Assert.Equal(card.Comparison.Execution!.Benchmark.Samples, sampleGrid.Items.Cast<BenchmarkSample>());
            ICommand[] applicationCommands = [vm.OptimizeCommand, vm.OptimizeAndMeasureCommand, vm.FetchPlanCommand,
                card.MeasureCommand, card.CancelCommand, card.PreviewRoutineCommand, card.ApplyRoutineCommand, card.CancelRoutineCommand];
            // DataGrid's built-in selection commands remain available; this page must not start application work.
            Assert.DoesNotContain(Descendants(details).OfType<Button>(), b => b.Command is not null && applicationCommands.Contains(b.Command));
            Assert.All(Descendants(details).OfType<TextBox>(), text => Assert.True(text.IsReadOnly));
            Assert.Empty(Descendants(details).OfType<PlanComparisonView>());
            SaveSnapshot(window, "measurement-details");
            Assert.Equal(1, measurement.Calls);

            measurement.Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
            running = ExecuteAsync(card.MeasureCommand);
            window.Close();
            Assert.True(measurement.Token.IsCancellationRequested);
            measurement.Response.SetResult(Comparison(card.Suggestion));
            await running;
            Assert.False(card.HasMeasurement);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task KnowledgeLinksReturnToThePreviousPageWithoutStartingMeasurement() => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var vm = CreateViewModel(measurement: measurement);
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            vm.SqlText = SingletonSql;
            await ExecuteAsync(vm.OptimizeCommand);
            Layout(window);
            var cards = (ItemsControl)window.FindName("SuggestedSqlList");
            var suggestion = Assert.Single(vm.SuggestionCards);
            var link = Descendants(cards).OfType<Button>().Single(b => Equals(b.Content, "Miért történik az átírás?"));
            link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Assert.Equal(5, vm.SelectedTabIndex);
            var back = (Button)window.FindName("PreviewBackButton");
            Assert.True(back.IsEnabled);
            Assert.Same(vm.BackCommand, back.Command);
            back.Command.Execute(null);
            Layout(window);
            Assert.Equal(3, vm.SelectedTabIndex);
            Assert.Same(suggestion, Assert.Single(vm.SuggestionCards));
            Assert.Equal(0, measurement.Calls);
            Assert.Equal(SingletonSql, vm.SqlText);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task OptionalRewriteChoicesAreBoundInsideSuggestedSqlPage() => OnStaAsync(async () =>
    {
        var measurement = new DeferredMeasurement();
        var vm = CreateViewModel(measurement: measurement);
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            vm.SqlText = "SELECT customer_id FROM orders WHERE lower(status) = 'paid';";
            await ExecuteAsync(vm.OptimizeCommand);
            Layout(window);
            var choices = (ExperimentalRewriteView)window.FindName("OptionalRewriteChoices");
            Assert.Same(vm.Experimental, choices.DataContext);
            Assert.Equal(Visibility.Visible, choices.Visibility);
            Assert.True(choices.IsEnabled);
            Assert.NotEmpty(vm.Experimental!.Options);
            Assert.Contains(Descendants(choices).OfType<CheckBox>(), box => !string.IsNullOrWhiteSpace(box.Content as string));
            SaveSnapshot(window, "optional-rewrites");
            Assert.Equal(0, measurement.Calls);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task ConnectionWindowKeepsSavedSelectionCompactAndClearsPasswordOnProfileChange() => OnStaAsync(async () =>
    {
        string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var profiles = new DatabaseConnectionProfileService(System.IO.Path.Combine(directory, "connections.json"));
        var vm = new DatabaseConnectionViewModel(new ImmediateConnection(), new DatabaseSession(), profiles);
        await vm.LoadProfilesAsync();
        Assert.True(vm.IsEditingProfile);
        vm.ProfileName = "Első";
        vm.Options.Database = "test";
        vm.Options.Username = "tester";
        await vm.SaveProfileAsync();
        vm.NewProfile();
        vm.ProfileName = "Második";
        vm.Options.Database = "test2";
        vm.Options.Username = "tester";
        await vm.SaveProfileAsync();
        await vm.LoadProfilesAsync();
        var window = new DatabaseConnectionWindow(vm);
        try
        {
            Layout(window);
            var editor = (Expander)window.FindName("ProfileEditor");
            var combo = (ComboBox)window.FindName("ProfilesComboBox");
            var password = (PasswordBox)window.FindName("ConnectionPasswordBox");
            var test = (Button)window.FindName("TestConnectionButton");
            Assert.False(editor.IsExpanded);
            Assert.False(test.IsEnabled);
            Assert.Equal(520, window.Width);
            Assert.Equal(SizeToContent.Height, window.SizeToContent);
            combo.SelectedIndex = 0;
            Layout(window);
            Assert.True(test.IsEnabled);
            password.Password = "first-secret";
            combo.SelectedIndex = 1;
            Layout(window);
            Assert.Empty(password.Password);
            Assert.False(editor.IsExpanded);
            Assert.Equal(vm.SelectedProfile!.Options.Database, vm.Options.Database);
            password.Password = "fresh-secret";
            test.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Assert.Contains("Sikeres kapcsolódás", ((TextBlock)window.FindName("ConnectionStatus")).Text);
            editor.IsExpanded = true;
            Layout(window);
            ((TextBox)window.FindName("PortTextBox")).Text = "hibás";
            Layout(window);
            Assert.False(test.IsEnabled);
            Assert.False(((Button)window.FindName("UseConnectionButton")).IsEnabled);
            ((TextBox)window.FindName("PortTextBox")).Text = "5432";
            vm.NewProfile();
            Layout(window);
            Assert.True(editor.IsExpanded);
            Assert.Empty(password.Password);
        }
        finally
        {
            window.Close();
            if (System.IO.Directory.Exists(directory)) System.IO.Directory.Delete(directory, true);
        }
    });

    private sealed class ImmediateConnection : IDatabaseConnectionService
    {
        public Task<DatabaseConnectionInfo> TestConnectionAsync(DatabaseConnectionOptions options, string password, CancellationToken cancellationToken = default)
            => Task.FromResult(new DatabaseConnectionInfo { DatabaseName = options.Database, Username = options.Username, ServerVersion = "test" });
    }

    [Fact]
    public Task RoutineSearchDiscardsLateSearchAndConnectionResults() => OnStaAsync(async () =>
    {
        var service = new FakeRoutineCatalog { SearchReply = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var session = CreateSession();
        var vm = new RoutineBrowserViewModel(service, session);
        var running = vm.SearchAsync();
        vm.NameFilter = "new";
        Assert.True(service.LastToken.IsCancellationRequested);
        service.SearchReply.SetResult(service.Results);
        await running;
        Assert.Empty(vm.Routines);
        service.SearchReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        running = vm.SearchAsync();
        session.Set(new DatabaseConnectionOptions { Database = "other", Username = "tester" }, "new-password");
        vm.RefreshConnection();
        service.SearchReply.SetResult(service.Results);
        await running;
        Assert.Empty(vm.Routines);
        Assert.Empty(vm.Definition);
        Assert.True(vm.CanSearch);
    });

    [Fact]
    public Task RoutineSelectionDiscardsOlderDefinitionAndSupportsCancellationAndRetry() => OnStaAsync(async () =>
    {
        var service = new FakeRoutineCatalog();
        var vm = new RoutineBrowserViewModel(service, CreateSession());
        await vm.SearchAsync();
        vm.SelectedRoutine = service.Results[0];
        var firstToken = service.LastToken;
        vm.SelectedRoutine = service.Results[1];
        Assert.True(firstToken.IsCancellationRequested);
        service.Definitions[1].SetResult("old definition");
        service.Definitions[2].SetResult("new definition");
        await UntilAsync(() => !vm.IsBusy);
        Assert.Equal("new definition", vm.Definition);
        Assert.Equal((uint)2, vm.SelectedRoutine!.Oid);
        service.SearchReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = vm.SearchAsync();
        vm.Cancel();
        service.SearchReply.SetResult(service.Results);
        await running;
        Assert.Empty(vm.Routines);
        service.SearchReply = null;
        await vm.SearchAsync();
        Assert.Equal(2, vm.Routines.Count);
    });

    [Fact]
    public Task RoutineSearchReportsEmptyLimitedAndFailedRequests() => OnStaAsync(async () =>
    {
        var service = new FakeRoutineCatalog { Results = [] };
        var vm = new RoutineBrowserViewModel(service, CreateSession());
        await vm.SearchAsync();
        Assert.Contains("Nincs", vm.Status);
        service.Results = Enumerable.Range(1, 201).Select(i => new DatabaseRoutine((uint)i, "public", "f" + i, "f", "")).ToArray();
        await vm.SearchAsync();
        Assert.Equal(200, vm.Routines.Count);
        Assert.Contains("Szűkítsd", vm.Status);
        service.SearchReply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = vm.SearchAsync();
        service.SearchReply.SetException(new InvalidOperationException("private error details"));
        await running;
        Assert.DoesNotContain("private error", vm.Status);
        Assert.Contains("nem sikerült", vm.Status);
        Assert.True(vm.CanSearch);
        Assert.Empty(vm.Routines);
    });

    [Fact]
    public Task WindowShowsRoutineListAndSelectedDefinition() => OnStaAsync(async () =>
    {
        var service = new FakeRoutineCatalog();
        var vm = new QuickOptimizationViewModel(new FileDialogService(), new TextFileReader(), CreateSession(),
            CreateWorkflow(), new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), routineCatalog: service);
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            ((TabItem)window.FindName("RoutineSearchTab")).IsSelected = true;
            Layout(window);
            var button = (Button)window.FindName("SearchRoutinesButton");
            Assert.Same(vm.RoutineBrowser.SearchCommand, button.Command);
            await ExecuteAsync(button.Command);
            Layout(window);
            var grid = (DataGrid)window.FindName("RoutineResults");
            Assert.Equal(2, grid.Items.Count);
            Assert.Equal(4, grid.Columns.Count);
            grid.SelectedIndex = 0;
            const string definition = "CREATE OR REPLACE FUNCTION public.probe(x integer) RETURNS integer LANGUAGE sql AS $$ SELECT x $$;";
            service.Definitions[1].SetResult(definition);
            await UntilAsync(() => !vm.RoutineBrowser.IsBusy);
            Layout(window);
            var sql = (TextBox)window.FindName("RoutineDefinition");
            Assert.True(sql.IsReadOnly);
            Assert.Equal(SqlDisplayFormatter.Format(definition), sql.Text);
            Assert.Empty(vm.SqlText);
            grid.SelectedIndex = 1;
            window.Close();
            Assert.True(service.LastToken.IsCancellationRequested);
            service.Definitions[2].SetResult("late definition");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Empty(vm.RoutineBrowser.Definition);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task RoutineSourceFeedsParameterizedSqlIntoSuggestionAnalysis() => OnStaAsync(async () =>
    {
        var service = new FakeRoutineCatalog();
        var vm = new QuickOptimizationViewModel(new FileDialogService(), new TextFileReader(), CreateSession(),
            CreateWorkflow(), new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), routineCatalog: service);
        await vm.RoutineBrowser.SearchAsync();
        vm.InputSourceTabIndex = 2;
        vm.RoutineBrowser.SelectedRoutine = service.Results[0];
        service.Definitions[1].SetResult("CREATE FUNCTION public.probe(p_id integer) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.customer_id FROM public.orders o WHERE o.customer_id = p_id AND o.status IN ('paid', 'paid', 'new') $$");
        await UntilAsync(() => !vm.RoutineBrowser.IsBusy);
        Assert.True(vm.RoutineBrowser.CanPrepareAnalysis);
        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Contains("p_id", vm.StatusMessage);
        Assert.Empty(vm.RewriteSuggestions);
        Assert.Equal(2, vm.InputSourceTabIndex);
        Assert.Single(vm.RoutineBrowser.Parameters).SqlValue = "42";
        await ExecuteAsync(vm.OptimizeCommand);
        Assert.Equal(0, vm.InputSourceTabIndex);
        Assert.Equal(3, vm.SelectedTabIndex);
        Assert.Contains("42::int", vm.SqlText);
        Assert.DoesNotContain("CREATE", vm.SqlText);
        Assert.NotEmpty(vm.RewriteSuggestions);
    });

    [Fact]
    public Task RoutineUpdateRequiresReviewedPreviewAndMatchingMeasurementAndOnlySavesOnce() => OnStaAsync(async () =>
    {
        var update = new FakeRoutineUpdate();
        var measurement = new DeferredMeasurement();
        var vm = await RoutineUpdateViewModel(update, measurement);
        var card = Assert.Single(vm.SuggestionCards);
        Assert.True(card.HasRoutineUpdate);
        Assert.False(card.RoutineUpdateSucceeded);
        Assert.False(card.CanApplyRoutine);
        await ExecuteAsync(card.ApplyRoutineCommand);
        Assert.Equal(0, update.Calls);
        await ExecuteAsync(card.PreviewRoutineCommand);
        Assert.True(card.ShowRoutinePreview);
        Assert.False(card.CanApplyRoutine);
        Assert.Contains("p_id", card.RoutineUpdate!.ReplacementDefinition);
        Assert.DoesNotContain("42::int", card.RoutineUpdate.ReplacementDefinition);
        var measuring = ExecuteAsync(card.MeasureCommand);
        measurement.Response.SetResult(Comparison(card.Suggestion));
        await measuring;
        Assert.True(card.CanApplyRoutine);
        vm.SelectedTabIndex = 3;
        var window = new OptimizationPreviewWindow { DataContext = vm };
        try
        {
            Layout(window);
            var cards = (ItemsControl)window.FindName("SuggestedSqlList");
            foreach (var label in new[] { "Ellenőrzés és mérés", "Eredmények megtekintése", "Részletes magyarázat" })
            {
                var action = Assert.Single(Descendants(cards).OfType<Button>().Where(button => Equals(button.Content, label)));
                action.ApplyTemplate();
                var surface = (Border)action.Template.FindName("ButtonSurface", action);
                var background = Assert.IsType<SolidColorBrush>(surface.Background).Color;
                Assert.True(Contrast(Assert.IsType<SolidColorBrush>(action.Foreground).Color, background) >= 4.5);
                Assert.True(Contrast(Assert.IsType<SolidColorBrush>(surface.BorderBrush).Color, Color.FromRgb(220, 229, 236)) >= 3);
            }
            var feedback = Assert.Single(Descendants(cards).OfType<Border>().Where(border => border.Name == "RoutineUpdateFeedback"));
            Assert.Equal(Colors.Transparent, Assert.IsType<SolidColorBrush>(feedback.Background).Color);
            Assert.Contains(Descendants(cards).OfType<TextBox>(), t => t.IsReadOnly && t.Text == SqlDisplayFormatter.Format(card.RoutineUpdate.ReplacementDefinition));
            Assert.Contains(Descendants(cards).OfType<TextBlock>(), t => t.Text == card.RoutineTarget);
            await ExecuteAsync(card.PreviewRoutineCommand);
            Layout(window);
            Assert.Single(Descendants(cards).OfType<TextBox>());
            Assert.False(card.CanApplyRoutine);
            await ExecuteAsync(card.PreviewRoutineCommand);
            Layout(window);
            Assert.True(card.CanApplyRoutine);
            var applying = ExecuteAsync(card.ApplyRoutineCommand);
            Assert.False(vm.CanStartAnalysis);
            Assert.False(card.CanApplyRoutine);
            card.ApplyRoutineCommand.Execute(null);
            Assert.Equal(1, update.Calls);
            Assert.Equal(card.RoutineUpdate, update.Request);
            update.Reply.SetResult();
            await applying;
            Assert.Contains("COMMIT", card.RoutineUpdateStatus);
            Assert.True(card.RoutineUpdateSucceeded);
            Layout(window);
            Assert.Equal(Color.FromRgb(201, 233, 211), Assert.IsType<SolidColorBrush>(feedback.Background).Color);
            Assert.Contains(Descendants(feedback).OfType<TextBlock>(), text => text.Text == "Sikeres rutinmódosítás" && text.Visibility == Visibility.Visible);
            var feedbackText = Assert.Single(Descendants(feedback).OfType<TextBlock>().Where(text => text.Name == "RoutineUpdateStatusText"));
            Assert.True(Contrast(Assert.IsType<SolidColorBrush>(feedbackText.Foreground).Color, Assert.IsType<SolidColorBrush>(feedback.Background).Color) >= 4.5);
            feedback.BringIntoView();
            Layout(window);
            SaveSnapshot(window, "routine-update-success");
            Assert.False(card.CanApplyRoutine);
            await ExecuteAsync(card.ApplyRoutineCommand);
            Assert.Equal(1, update.Calls);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(ResultCheckStatus.MatchingRows, true)]
    [InlineData(ResultCheckStatus.Different, false)]
    [InlineData(ResultCheckStatus.Inconclusive, false)]
    [InlineData(ResultCheckStatus.NotChecked, false)]
    public Task UnverifiedOrEmptyRoutineCannotBeApplied(ResultCheckStatus status, bool empty) => OnStaAsync(async () =>
    {
        var update = new FakeRoutineUpdate();
        var measurement = new DeferredMeasurement();
        var vm = await RoutineUpdateViewModel(update, measurement);
        var card = Assert.Single(vm.SuggestionCards);
        await ExecuteAsync(card.PreviewRoutineCommand);
        var measuring = ExecuteAsync(card.MeasureCommand);
        measurement.Response.SetResult(Comparison(card.Suggestion, status, empty));
        await measuring;
        Assert.False(card.CanApplyRoutine);
        await ExecuteAsync(card.ApplyRoutineCommand);
        Assert.Equal(0, update.Calls);
    });

    [Theory]
    [InlineData("sql")]
    [InlineData("parameter")]
    [InlineData("selection")]
    [InlineData("connection")]
    public Task ChangedRoutineContextInvalidatesApply(string change) => OnStaAsync(async () =>
    {
        var update = new FakeRoutineUpdate();
        var measurement = new DeferredMeasurement();
        var session = CreateSession();
        var vm = await RoutineUpdateViewModel(update, measurement, session);
        var card = Assert.Single(vm.SuggestionCards);
        await ExecuteAsync(card.PreviewRoutineCommand);
        var measuring = ExecuteAsync(card.MeasureCommand);
        measurement.Response.SetResult(Comparison(card.Suggestion));
        await measuring;
        Assert.True(card.CanApplyRoutine);
        switch (change)
        {
            case "sql": vm.SqlText += " "; break;
            case "parameter": vm.RoutineBrowser.Parameters[0].SqlValue = "7"; break;
            case "selection": vm.RoutineBrowser.SelectedRoutine = null; break;
            case "connection": session.Set(new() { Database = "other", Username = "tester" }, ""); vm.RefreshConnectionStatus(); break;
        }
        Assert.False(card.CanApplyRoutine);
        Assert.False(card.ShowRoutinePreview);
        await ExecuteAsync(card.ApplyRoutineCommand);
        Assert.Equal(0, update.Calls);
    });

    [Fact]
    public Task CloseCancelsUpdateAndUnknownCommitBlocksBlindRetry() => OnStaAsync(async () =>
    {
        var update = new FakeRoutineUpdate();
        var measurement = new DeferredMeasurement();
        var vm = await RoutineUpdateViewModel(update, measurement);
        var card = Assert.Single(vm.SuggestionCards);
        await ExecuteAsync(card.PreviewRoutineCommand);
        var measuring = ExecuteAsync(card.MeasureCommand);
        measurement.Response.SetResult(Comparison(card.Suggestion));
        await measuring;
        var window = new OptimizationPreviewWindow { DataContext = vm };
        var applying = ExecuteAsync(card.ApplyRoutineCommand);
        window.Close();
        Assert.True(update.Token.IsCancellationRequested);
        update.Reply.SetException(new RoutineCommitUncertainException("A véglegesítés nem igazolt; töltsd be újra.", new System.IO.IOException("connection lost")));
        await applying;
        Assert.Contains("nem igazolt", card.RoutineUpdateStatus);
        Assert.False(card.RoutineUpdateSucceeded);
        Assert.False(card.CanApplyRoutine);
        await ExecuteAsync(card.ApplyRoutineCommand);
        Assert.Equal(1, update.Calls);
    });

    private static async Task<QuickOptimizationViewModel> RoutineUpdateViewModel(FakeRoutineUpdate update, DeferredMeasurement measurement, DatabaseSession? session = null)
    {
        var catalog = new FakeRoutineCatalog();
        var vm = new QuickOptimizationViewModel(new FileDialogService(), new TextFileReader(), session ?? CreateSession(),
            CreateWorkflow(), new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), measurement, catalog, update);
        await vm.RoutineBrowser.SearchAsync();
        vm.RoutineBrowser.SelectedRoutine = catalog.Results[0];
        catalog.Definitions[1].SetResult("CREATE FUNCTION public.probe(p_id integer) RETURNS SETOF integer LANGUAGE sql AS $$ SELECT o.customer_id FROM public.orders o WHERE o.customer_id = p_id AND o.status IN ('paid', 'paid', 'new') $$");
        await UntilAsync(() => !vm.RoutineBrowser.IsBusy);
        vm.RoutineBrowser.Parameters[0].SqlValue = "42";
        vm.InputSourceTabIndex = 2;
        await ExecuteAsync(vm.OptimizeCommand);
        return vm;
    }

    private sealed class FakeRoutineUpdate : IRoutineUpdateService
    {
        public int Calls { get; private set; }
        public CancellationToken Token { get; private set; }
        public RoutineUpdateRequest? Request { get; private set; }
        public TaskCompletionSource Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task ApplyAsync(DatabaseConnectionOptions options, string password, RoutineUpdateRequest request, CancellationToken token = default)
        {
            Calls++;
            Token = token;
            Request = request;
            await Reply.Task;
            token.ThrowIfCancellationRequested();
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class FakeRoutineCatalog : IRoutineCatalogService
    {
        public IReadOnlyList<DatabaseRoutine> Results { get; set; } = [new(1, "public", "probe", "f", "x integer"), new(2, "public", "probe", "f", "x text")];
        public TaskCompletionSource<IReadOnlyList<DatabaseRoutine>>? SearchReply { get; set; }
        public Dictionary<uint, TaskCompletionSource<string?>> Definitions { get; } = [];
        public CancellationToken LastToken { get; private set; }
        public Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default)
        {
            LastToken = token;
            return SearchReply?.Task ?? Task.FromResult(Results);
        }
        public Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default)
        {
            LastToken = token;
            Definitions[routine.Oid] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return Definitions[routine.Oid].Task;
        }
    }

    private static DatabaseSession CreateSession()
    {
        var session = new DatabaseSession();
        session.Set(new DatabaseConnectionOptions { Database = "test", Username = "tester" }, "test-only-password");
        return session;
    }

    private static QuickOptimizationViewModel CreateViewModel(IAnalysisWorkflowService? workflow = null,
        IQuickOptimizationMeasurementService? measurement = null, DatabaseSession? session = null) =>
        new(new FileDialogService(), new TextFileReader(), session ?? CreateSession(),
            workflow ?? CreateWorkflow(), new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), measurement);

    private static SqlRewriteComparison Comparison(SqlRewriteSuggestion suggestion, ResultCheckStatus status = ResultCheckStatus.MatchingRows, bool empty = false)
    {
        var plan = new ExecutionPlan(1, new PlanNode { NodeType = "Result" });
        var original = new CombinedAnalysisResult(new(new SqlStatementSummary { StatementIndex = 1 }, plan), [], []);
        return new(original, suggestion, plan, [], [])
        {
            Execution = new(new(status, "Ellenőrzés", empty ? 0 : 1, empty ? 0 : 1),
                new QueryBenchmark([new(1, true, 10, 4), new(2, false, 11, 5), new(3, true, 12, 6)]), "", "", DateTimeOffset.UtcNow)
        };
    }

    private sealed class DeferredMeasurement : IQuickOptimizationMeasurementService
    {
        public TaskCompletionSource<SqlRewriteComparison> Response { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }
        public int Pairs { get; private set; }
        public CancellationToken Token { get; private set; }
        public IProgress<string>? Progress { get; private set; }
        public DatabaseConnectionOptions? Options { get; private set; }
        public Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password,
            int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            Pairs = measurementPairs;
            Token = cancellationToken;
            Progress = progress;
            Options = options;
            return Response.Task;
        }
    }

    private static IAnalysisWorkflowService CreateWorkflow() => MainViewModelDependencies.Create(AppSettingsLoader.Load()).Workflow;

    private static Task ExecuteAsync(ICommand command)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            if (!command.CanExecute(null))
                return;
            command.CanExecuteChanged -= handler;
            completion.TrySetResult();
        };
        command.CanExecuteChanged += handler;
        command.Execute(null);
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    private static Task OnStaAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await action(); completion.TrySetResult(); }
                catch (Exception ex) { completion.TrySetException(ex); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }

    private static void Layout(Window window)
    {
        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(1180, 780));
        root.Arrange(new Rect(0, 0, 1180, 780));
        root.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        root.UpdateLayout();
    }

    private static double Contrast(Color first, Color second)
    {
        static double Channel(byte value) { double n = value / 255.0; return n <= 0.04045 ? n / 12.92 : Math.Pow((n + 0.055) / 1.055, 2.4); }
        static double Light(Color color) => 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        double a = Light(first), b = Light(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static void SaveSnapshot(Window window, string name)
    {
        string? workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        if (string.IsNullOrEmpty(workspace)) return;
        var root = (FrameworkElement)window.Content;
        var content = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        content.Render(root);
        var canvas = new DrawingVisual();
        using (var drawing = canvas.RenderOpen())
        {
            var bounds = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            drawing.DrawRectangle(window.Background, null, bounds);
            drawing.DrawImage(content, bounds);
        }
        var target = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(canvas);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        var directory = System.IO.Path.Combine(workspace, "TestResults", "Windows", "preview");
        System.IO.Directory.CreateDirectory(directory);
        using var output = System.IO.File.Create(System.IO.Path.Combine(directory, name + ".png"));
        encoder.Save(output);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private sealed class DeferredWorkflow(IAnalysisWorkflowService inner) : IAnalysisWorkflowService
    {
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<SqlDocumentAnalysis> AnalyzeSqlAsync(string sql, CancellationToken token = default)
        {
            await Continue.Task;
            return await inner.AnalyzeSqlAsync(sql, token);
        }
        public SqlParseSummary ParseSql(string sql) => inner.ParseSql(sql);
        public Task<IReadOnlyList<PlanAnalysisFinding>> AnalyzePlansAsync(IReadOnlyList<ExecutionPlan> plans, CancellationToken token = default) => throw new NotSupportedException();
        public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null) => throw new NotSupportedException();
        public CombinedAnalysisResult Combine(StatementPlanPair pair, IEnumerable<SqlAnalysisFinding> sqlFindings, IEnumerable<PlanAnalysisFinding> planFindings) => throw new NotSupportedException();
        public Task EnrichAsync(CombinedAnalysisResult result, DatabaseConnectionOptions options, string password, CancellationToken token = default) => throw new NotSupportedException();
        public IDatabaseMetadataService CreateMetadataReader(CombinedAnalysisResult result) => throw new NotSupportedException();
    }
}
