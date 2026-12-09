using System.IO;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    [Fact]
    public async Task RoutineWorkflowKeepsItsInputTabAndProducesMeasuredParameterizedSuggestion()
    {
        using var f = await RoutineFixture.CreateAsync();
        var sourceChanges = new List<int>();
        f.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(f.Vm.InputSourceTabIndex)) sourceChanges.Add(f.Vm.InputSourceTabIndex); };

        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);

        Assert.Empty(sourceChanges);
        Assert.Equal(2, f.Vm.InputSourceTabIndex);
        Assert.Equal(1, f.Vm.SelectedTabIndex);
        var card = Assert.Single(f.Vm.SuggestionCards);
        Assert.True(card.HasMeasurement);
        Assert.True(card.HasRoutineUpdate);
        Assert.Contains("p_id", card.RoutineUpdate!.ReplacementDefinition);
        Assert.DoesNotContain("42::int", card.RoutineUpdate.ReplacementDefinition);
        Assert.Contains("42::int", card.Suggestion.SuggestedSql);
        Assert.Contains("Az ellenőrzés kész", card.RoutineUpdateStatus);
        Assert.Contains("előnézete", card.RoutineUpdateStatus);
        Assert.True(f.Vm.Plans.HasComparison);
        Assert.Equal(1, f.Measurement.Calls);
        Assert.Equal(0, f.Update.Calls);
    }

    [Fact]
    public async Task RoutineSourceDisablesGeneralSqlActionsAndCannotRunTheEditorWorkflow()
    {
        using var f = await RoutineFixture.CreateAsync();
        f.Vm.SqlText = "SELECT customer_id FROM orders WHERE customer_id IN (42)";
        Assert.False(f.Vm.CanRunSqlActions);
        Assert.False(f.Vm.CanFetchPlan);
        await f.Vm.OptimizeAndMeasureAsync();
        await f.Vm.FetchPlanAsync();
        Assert.Equal(0, f.Workflow.SqlCalls);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);

        var changes = new List<string?>();
        f.Vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        f.Vm.InputSourceTabIndex = 0;
        Assert.True(f.Vm.CanRunSqlActions);
        Assert.True(f.Vm.CanFetchPlan);
        Assert.Contains(nameof(f.Vm.CanRunSqlActions), changes);
        Assert.Contains(nameof(f.Vm.CanFetchPlan), changes);
    }

    [Fact]
    public async Task AlreadyOptimizedRoutineExplainsWhyThereIsNoComparisonWithoutOpeningPlans()
    {
        using var f = await RoutineFixture.CreateAsync("SELECT o.id FROM public.orders o WHERE o.customer_id = p_id AND o.status = 'paid'");
        var navigations = new List<string>();
        f.Vm.NavigationRequested += navigations.Add;

        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);

        Assert.Equal(0, f.Vm.SelectedTabIndex);
        Assert.Equal(2, f.Vm.InputSourceTabIndex);
        Assert.Empty(navigations);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.False(f.Vm.Plans.HasPlan);
        Assert.Contains("nem készült új SQL vagy összehasonlítás", f.Vm.StatusMessage);
        Assert.DoesNotContain("paramétereket megőrző", f.Vm.StatusMessage);
        Assert.NotNull(f.Vm.RoutineBrowser.SelectedRoutine);
        Assert.Equal("42", Assert.Single(f.Vm.RoutineBrowser.Parameters).SqlValue);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
    }

    [Fact]
    public async Task RoutineWithOnlyOptionalRewriteOpensItsOptionsWithoutRunningAnUnchangedQuery()
    {
        using var f = await RoutineFixture.CreateAsync("SELECT o.id FROM public.orders o WHERE o.customer_id = p_id AND lower(o.status) = 'paid'");
        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);
        Assert.Equal(2, f.Vm.InputSourceTabIndex);
        Assert.Equal(3, f.Vm.SelectedTabIndex);
        Assert.True(f.Vm.HasExperimental);
        Assert.Contains("opcionális", f.Vm.StatusMessage);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
    }

    [Fact]
    public async Task MissingRoutineParameterKeepsInputVisibleAndNeverStartsDatabaseWork()
    {
        using var f = await RoutineFixture.CreateAsync();
        f.Vm.RoutineBrowser.Parameters[0].SqlValue = "";
        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);
        Assert.Equal(2, f.Vm.InputSourceTabIndex);
        Assert.Equal(0, f.Vm.SelectedTabIndex);
        Assert.Contains("p_id", f.Vm.StatusMessage);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.Equal(0, f.Workflow.SqlCalls);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
    }

    [Fact]
    public async Task RoutineSaveHasVisibleProgressAndFinishedStateWithoutDuplicateApplication()
    {
        using var f = await RoutineFixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        await ExecuteAsync(card.PreviewRoutineCommand);
        Assert.True(card.CanApplyRoutine);
        Assert.Contains("Nézd át a definíciót", card.RoutineUpdateStatus);
        f.Update.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var notifications = new List<string?>();
        card.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);

        var applying = ExecuteAsync(card.ApplyRoutineCommand);
        Assert.True(card.IsApplyingRoutine);
        Assert.Equal("Mentés folyamatban…", card.RoutineApplyButtonText);
        Assert.Contains("folyamatban", f.Vm.StatusMessage);
        Assert.False(card.CanApplyRoutine);
        f.Update.Reply.SetResult();
        await applying;

        Assert.True(card.RoutineUpdateFinished);
        Assert.True(card.RoutineUpdateSucceeded);
        Assert.Equal("Módosítás mentve", card.RoutineApplyButtonText);
        Assert.Contains(nameof(card.RoutineUpdateFinished), notifications);
        Assert.Contains(nameof(card.RoutineApplyButtonText), notifications);
        Assert.Contains("COMMIT", f.Vm.StatusMessage);
        Assert.DoesNotContain("előbb ellenőrizd", card.RoutineUpdateStatus);
        Assert.False(card.CanApplyRoutine);
        await ExecuteAsync(card.ApplyRoutineCommand);
        Assert.Equal(1, f.Update.Calls);

        f.Session.Set(new() { Database = "other", Username = "tester" }, "");
        f.Vm.RefreshConnectionStatus();
        Assert.True(card.RoutineUpdateSucceeded);
        Assert.Contains("COMMIT", card.RoutineUpdateStatus);
        Assert.Contains("már elmentettük", card.MeasurementStatus);
        Assert.DoesNotContain("mérd újra ezt", card.MeasurementStatus);
        Assert.False(card.CanApplyRoutine);
    }

    [Theory]
    [InlineData(ResultCheckStatus.MatchingRows, 0, "nem adtak vissza sort")]
    [InlineData(ResultCheckStatus.Different, 1, "eltérnek")]
    [InlineData(ResultCheckStatus.Inconclusive, 1, "nem sikerült igazolni")]
    public async Task RoutineMeasurementExplainsWhyApplicationIsUnavailable(ResultCheckStatus status, int rows, string expected)
    {
        using var f = await RoutineFixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        f.Measurement.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var measuring = ExecuteAsync(card.MeasureCommand);
        var measured = f.Measurement.Last!;
        f.Measurement.Reply.SetResult(measured with { Execution = measured.Execution! with { ResultCheck = new(status, "check", rows, rows) } });
        await measuring;
        Assert.Contains(expected, card.RoutineUpdateStatus);
        await ExecuteAsync(card.PreviewRoutineCommand);
        Assert.False(card.CanApplyRoutine);
        Assert.Equal(0, f.Update.Calls);
    }

    [Fact]
    public async Task FailedRoutineSaveKeepsItsOutcomeWhenAvailabilityIsRefreshed()
    {
        using var f = await RoutineFixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);
        var card = Assert.Single(f.Vm.SuggestionCards);
        await ExecuteAsync(card.PreviewRoutineCommand);
        f.Update.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var applying = ExecuteAsync(card.ApplyRoutineCommand);
        f.Update.Reply.SetException(new IOException("test connection failure"));
        await applying;

        string failure = card.RoutineUpdateStatus;
        Assert.Contains("nem sikerült", failure);
        Assert.False(card.RoutineUpdateFinished);
        Assert.False(card.RoutineUpdateSucceeded);
        Assert.Equal("Alkalmazás az adatbázison", card.RoutineApplyButtonText);
        f.Vm.RefreshConnectionStatus();
        f.Vm.InputSourceTabIndex = 0;
        f.Vm.InputSourceTabIndex = 2;
        Assert.Equal(failure, card.RoutineUpdateStatus);
        Assert.Contains("nem sikerült", f.Vm.StatusMessage);
    }

    private sealed class RoutineFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "routine-workflow", Guid.NewGuid().ToString("N"));
        public DatabaseSession Session { get; } = new();
        public Workflow Workflow { get; } = new();
        public Measurement Measurement { get; } = new();
        public Explain Explain { get; } = new();
        public RoutineUpdate Update { get; } = new();
        public QuickOptimizationViewModel Vm { get; private set; } = null!;

        public static async Task<RoutineFixture> CreateAsync(string body = "SELECT o.id FROM public.orders o WHERE o.customer_id = p_id AND o.status IN ('paid', 'paid')")
        {
            var f = new RoutineFixture();
            var settings = new UserSettingsService(Path.Combine(f._directory, "settings.json"));
            await settings.SaveAsync(new() { HistoryDirectory = Path.Combine(f._directory, "history"), SaveAnalysisHistory = false });
            f.Session.Set(new() { Database = "test", Username = "tester" }, "test-only-password");
            var catalog = new RoutineCatalog(body);
            f.Vm = new(new FileDialogService(), new Reader(), f.Session, f.Workflow,
                new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), f.Measurement,
                routineCatalog: catalog, routineUpdate: f.Update, explainService: f.Explain, history: new QuickHistoryViewModel(settings));
            await f.Vm.RoutineBrowser.SearchAsync();
            f.Vm.RoutineBrowser.SelectedRoutine = catalog.Routine;
            f.Vm.RoutineBrowser.Parameters[0].SqlValue = "42";
            f.Vm.InputSourceTabIndex = 2;
            return f;
        }

        public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
    }

    private sealed class RoutineCatalog(string body) : IRoutineCatalogService
    {
        public DatabaseRoutine Routine { get; } = new(1, "public", "probe", "f", "p_id integer");
        public Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default)
            => Task.FromResult<IReadOnlyList<DatabaseRoutine>>([Routine]);
        public Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default)
            => Task.FromResult<string?>($"CREATE FUNCTION public.probe(p_id integer) RETURNS SETOF integer LANGUAGE sql AS $$ {body} $$");
    }

    private sealed class RoutineUpdate : IRoutineUpdateService
    {
        public int Calls;
        public TaskCompletionSource? Reply;
        public Task ApplyAsync(DatabaseConnectionOptions options, string password, RoutineUpdateRequest request, CancellationToken token = default)
        {
            Calls++;
            return Reply?.Task ?? Task.CompletedTask;
        }
    }
}
