using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using System.IO;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    [Fact]
    public async Task RoutineMeasurementBlocksSqlActionsUntilItFinishes()
    {
        using var f = await RoutineFixture.CreateAsync();
        var pending = new TaskCompletionSource<SqlPlanVisualizer.Core.Models.Database.RoutineTestReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Vm.SqlText = Sql;
        f.Service.TestReply = pending;
        var running = f.OpenAndMeasureAsync();
        var call = Assert.Single(f.Service.Tests);
        f.Vm.InputSourceTabIndex = 0;
        Assert.False(f.Vm.CanRunSqlActions);
        Assert.False(f.Vm.CanFetchPlan);
        await f.Vm.FetchPlanAsync();
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.Equal(0, f.Workflow.SqlCalls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
        pending.SetResult(RoutineWorkflowFake.Result(call));
        await running;
        Assert.True(f.Vm.CanRunSqlActions);
    }

    [Fact]
    public async Task SqlPlanFetchBlocksRoutineOperationsUntilItFinishes()
    {
        using var f = await RoutineFixture.CreateAsync();
        await f.OpenAndMeasureAsync();
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        f.Vm.InputSourceTabIndex = 0;
        f.Vm.SqlText = Sql;
        f.Explain.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = f.Vm.FetchPlanAsync();
        Assert.True(f.Vm.IsFetchingPlan);
        Assert.False(f.Vm.RoutineBatch.CanScan);
        Assert.False(f.Vm.RoutineBatch.CanReview);
        Assert.False(f.Vm.RoutineBatch.CanSaveSelected);
        int tests = f.Service.Tests.Count;
        await f.Vm.RoutineBatch.ReviewAsync();
        await f.Vm.RoutineBatch.SaveSelectedAsync();
        await f.Vm.RoutineBatch.ScanAsync();
        Assert.Equal(tests, f.Service.Tests.Count);
        Assert.Equal(0, f.Service.ApplyCalls);
        f.Explain.Reply.SetResult(PlanJson);
        await running;
        Assert.True(f.Vm.RoutineBatch.CanScan);
    }

    [Fact]
    public async Task SelectedRoutineUsesTheSharedSelectWorkspaceAndKeepsItsSourceTab()
    {
        using var f = await RoutineFixture.CreateAsync();
        var sourceChanges = new List<int>();
        f.Vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(f.Vm.InputSourceTabIndex)) sourceChanges.Add(f.Vm.InputSourceTabIndex); };
        await f.OpenAndMeasureAsync();
        Assert.Empty(sourceChanges);
        Assert.Equal(2, f.Vm.InputSourceTabIndex);
        Assert.Equal(Screen.Routines, f.Vm.SelectedScreen);
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        Assert.Equal(f.Catalog.Source, item.Plan.Source);
        Assert.Contains("DECLARE", item.Plan.ReplacementDefinition);
        Assert.Contains("p_id", item.Plan.ReplacementDefinition);
        Assert.Equal("42", Assert.Single(Assert.Single(item.Cases).Parameters).SqlValue);
        Assert.True(item.Report!.CanApply);
        Assert.Single(f.Service.Tests);
        Assert.Equal(0, f.Service.ApplyCalls);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Workflow.SqlCalls);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.False(f.Vm.Plans.HasComparison);
    }

    [Fact]
    public async Task OpeningAMeasuredSelectShowsItsPlansWithoutStartingAnotherMeasurement()
    {
        using var f = await RoutineFixture.CreateAsync();
        await f.OpenAndMeasureAsync();
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        var row = Assert.Single(item.TestResults);
        Assert.True(row.HasPlans);
        Screen? destination = null;
        f.Vm.NavigationRequested += value => destination = value;
        await ExecuteAsync(row.OpenPlansCommand);
        Assert.Equal(Screen.Plans, destination);
        Assert.True(f.Vm.Plans.HasComparison);
        var comparison = f.Vm.Plans.Comparison!;
        Assert.NotSame(comparison.Original.Pair.Statement, comparison.SuggestedStatement);
        Assert.Same(comparison.SuggestedStatement, f.Vm.Plans.Suggested!.Pair.Statement);
        Assert.Equal("Rutin SELECT-jének mérése", f.Vm.CaptureCurrent(includeSources: true)!.Label);
        Assert.Single(f.Service.Tests);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task ReturningToRoutinesKeepsThePreparedCasesResultsAndPreviewWithoutRepeatingWork()
    {
        using var f = await RoutineFixture.CreateAsync();
        await f.OpenAndMeasureAsync();
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        var report = item.Report;
        var testCase = Assert.Single(item.Cases);
        await item.PrepareDefinitionDisplayAsync();
        Assert.NotNull(item.DefinitionDisplay);
        int prepared = f.Service.Prepared.Count;
        f.Catalog.Sources = [];

        f.Vm.SelectedScreen = Screen.Plans;
        Assert.Equal("Vissza: Rutinok", f.Vm.BackToolTip);
        f.Vm.SelectedScreen = Screen.Results;
        f.Vm.SelectedScreen = Screen.Routines;

        Assert.Same(item, Assert.Single(f.Vm.RoutineBatch.Items));
        Assert.Same(item, f.Vm.RoutineBatch.SelectedItem);
        Assert.Same(testCase, Assert.Single(item.Cases));
        Assert.Equal("42", Assert.Single(testCase.Parameters).SqlValue);
        Assert.Same(report, item.Report);
        Assert.NotNull(item.DefinitionDisplay);
        Assert.Equal(prepared, f.Service.Prepared.Count);
        Assert.Single(f.Service.Tests);
        Assert.Empty(f.Service.Suggestions);
        Assert.Equal(0, f.Service.ApplyCalls);
        Assert.False(f.Vm.RoutineBatch.IsBusy);
    }

    [Fact]
    public async Task StartingARoutineClearsPreviousSqlResultsWithoutChangingTheRoutineSourceTab()
    {
        using var f = await RoutineFixture.CreateAsync();
        f.Vm.InputSourceTabIndex = 0;
        f.Vm.SqlText = Sql;
        await f.Vm.OptimizeAndMeasureAsync();
        Assert.True(Assert.Single(f.Vm.SuggestionCards).HasMeasurement);
        Assert.True(f.Vm.Plans.HasComparison);
        int sqlCalls = f.Workflow.SqlCalls, measurements = f.Measurement.Calls;
        f.Vm.InputSourceTabIndex = 2;
        await f.OpenAndMeasureAsync();
        Assert.Equal(2, f.Vm.InputSourceTabIndex);
        Assert.Equal(Screen.Routines, f.Vm.SelectedScreen);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.False(f.Vm.Plans.HasPlan);
        Assert.False(f.Vm.Plans.HasComparison);
        Assert.Empty(f.Vm.Diagnostics.Items);
        Assert.True(Assert.Single(f.Vm.RoutineBatch.Items).Report!.CanApply);
        Assert.Equal(sqlCalls, f.Workflow.SqlCalls);
        Assert.Equal(measurements, f.Measurement.Calls);
    }

    [Fact]
    public async Task LegacyAnalysisEntryOnRoutineTabAlsoUsesTheCommonRoutinePipeline()
    {
        using var f = await RoutineFixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeCommand);
        Assert.Equal(Screen.Routines, f.Vm.SelectedScreen);
        Assert.Null(Assert.Single(f.Vm.RoutineBatch.Items).Report);
        Assert.Empty(f.Service.Tests);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Workflow.SqlCalls);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task SingleAndBatchEntryPointsShareTheSameServiceAndSelectResults()
    {
        using var f = await RoutineFixture.CreateAsync();
        await f.OpenAndMeasureAsync();
        var first = Assert.Single(f.Service.Tests);
        await f.Vm.RoutineBatch.ScanAsync();
        foreach (var candidate in f.Vm.RoutineBatch.Candidates) candidate.IsSelected = true;
        await f.Vm.RoutineBatch.PrepareSelectedAsync();
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        item.Cases[0].Parameters[0].SqlValue = "42";
        await f.Vm.RoutineBatch.ReviewAsync();
        Assert.Equal(2, f.Service.Tests.Count);
        var second = f.Service.Tests[1];
        Assert.Equal(first.Plan.Source, second.Plan.Source);
        Assert.Equal(first.Plan.ReplacementDefinition, second.Plan.ReplacementDefinition);
        Assert.Equal(first.Cases[0].Arguments, second.Cases[0].Arguments);
        Assert.True(item.Report!.CanApply);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Workflow.SqlCalls);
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
        Assert.Empty(f.Service.Tests);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
        f.Vm.InputSourceTabIndex = 0;
        Assert.True(f.Vm.CanRunSqlActions);
        Assert.True(f.Vm.CanFetchPlan);
    }

    [Fact]
    public async Task SelectedRoutineMeasuresOnTheSelectedConnectionWithoutAnotherDatabase()
    {
        using var f = await RoutineFixture.CreateAsync();
        await f.OpenAndMeasureAsync();
        Assert.Equal(Screen.Routines, f.Vm.SelectedScreen);
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        Assert.True(item.Plan.HasChanges);
        Assert.True(item.CanTest);
        Assert.NotNull(item.Report);
        Assert.Equal("source", item.Report.TestTarget);
        Assert.Equal("source", Assert.Single(f.Service.Tests).Source.Database);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Workflow.SqlCalls);
    }

    [Fact]
    public async Task RoutineWithoutApplicableRewriteKeepsItsDefinitionAndExplainsWhyItCannotRun()
    {
        using var f = await RoutineFixture.CreateAsync(produceChanges: false);
        Assert.False(f.Vm.RoutineBrowser.CanPrepareAnalysis);
        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);
        Assert.Equal(2, f.Vm.InputSourceTabIndex);
        Assert.Equal(Screen.Input, f.Vm.SelectedScreen);
        Assert.Equal(f.Catalog.Source.Definition, f.Vm.RoutineBrowser.Definition);
        Assert.Contains("nem találtak átírható SQL-t", f.Vm.StatusMessage);
        Assert.Empty(f.Vm.RoutineBatch.Items);
        Assert.Empty(f.Service.Tests);
        Assert.Equal(0, f.Service.ApplyCalls);
        Assert.Equal(0, f.Measurement.Calls);
        Assert.Equal(0, f.Workflow.SqlCalls);
        Assert.Equal(0, f.Explain.ActualCalls + f.Explain.EstimatedCalls);
        Assert.Empty(f.Vm.SuggestionCards);
        Assert.False(f.Vm.Plans.HasPlan);
    }

    [Fact]
    public async Task MissingParameterCanBeFilledInTheSharedWorkspaceWithoutLosingTheRoutine()
    {
        using var f = await RoutineFixture.CreateAsync();
        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);
        Assert.Equal(2, f.Vm.InputSourceTabIndex);
        Assert.Equal(Screen.Routines, f.Vm.SelectedScreen);
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        Assert.False(item.CanTest);
        Assert.Empty(f.Service.Tests);
        item.Cases[0].Parameters[0].SqlValue = "7";
        await f.Vm.RoutineBatch.TestItemAsync(item);
        Assert.True(item.Report!.CanApply);
        Assert.Equal("7", Assert.Single(f.Service.Tests).Cases[0].Arguments[0]);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    [Fact]
    public async Task OpeningARoutineWithoutParametersStillWaitsForAnExplicitMeasurement()
    {
        using var f = await RoutineFixture.CreateAsync();
        f.Service.InputParameters = [];
        await ExecuteAsync(f.Vm.OptimizeSelectedRoutineCommand);
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        Assert.Empty(Assert.Single(item.Cases).Parameters);
        Assert.True(item.CanTest);
        Assert.Null(item.Report);
        Assert.Empty(f.Service.Tests);
        Assert.Equal(Screen.Routines, f.Vm.SelectedScreen);
    }

    [Fact]
    public async Task ClearingWorkspaceCancelsAndDiscardsAnInFlightSelectMeasurement()
    {
        using var f = await RoutineFixture.CreateAsync();
        var pending = new TaskCompletionSource<SqlPlanVisualizer.Core.Models.Database.RoutineTestReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Service.TestReply = pending;
        var running = f.OpenAndMeasureAsync();
        var call = Assert.Single(f.Service.Tests);
        var item = Assert.Single(f.Vm.RoutineBatch.Items);
        f.Vm.ClearWorkspace();
        Assert.True(f.Service.LastToken.IsCancellationRequested);
        pending.SetResult(RoutineWorkflowFake.Result(call));
        await running;
        Assert.Empty(f.Vm.RoutineBatch.Items);
        Assert.Null(item.Report);
        Assert.Equal(Screen.Input, f.Vm.SelectedScreen);
        Assert.Equal(0, f.Service.ApplyCalls);
    }

    private sealed class RoutineFixture : IDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "routine-workflow", Guid.NewGuid().ToString("N"));
        public DatabaseSession Session { get; } = new();
        public Workflow Workflow { get; } = new();
        public Measurement Measurement { get; } = new();
        public Explain Explain { get; } = new();
        public RoutineWorkflowFake Service { get; } = new();
        public RoutineWorkflowCatalog Catalog { get; } = new();
        public QuickOptimizationViewModel Vm { get; private set; } = null!;

        public static async Task<RoutineFixture> CreateAsync(bool produceChanges = true)
        {
            var f = new RoutineFixture();
            f.Service.ProduceChanges = produceChanges;
            var settings = new UserSettingsService(Path.Combine(f._directory, "settings.json"));
            await settings.SaveAsync(new() { HistoryDirectory = Path.Combine(f._directory, "history"), SaveAnalysisHistory = false });
            f.Session.Set(new() { Database = "source", Username = "tester" }, "source-only-password");
            f.Vm = new(new FileDialogService(), new Reader(), f.Session, f.Workflow,
                new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), f.Measurement,
                routineCatalog: f.Catalog, routineScanCatalog: f.Catalog, explainService: f.Explain,
                history: new QuickHistoryViewModel(settings), routineOptimization: f.Service);
            f.Vm.RoutineBrowser.NameFilter = f.Catalog.Source.Routine.Name;
            await f.Vm.RoutineBrowser.SearchAsync();
            f.Vm.RoutineBrowser.SelectedRoutine = f.Catalog.Source.Routine;
            f.Vm.InputSourceTabIndex = 2;
            return f;
        }
        public async Task OpenAndMeasureAsync()
        {
            await ExecuteAsync(Vm.OptimizeSelectedRoutineCommand);
            var item = Assert.Single(Vm.RoutineBatch.Items);
            Assert.Empty(Service.Tests);
            Assert.Null(item.Report);
            Assert.Empty(Assert.Single(Assert.Single(item.Cases).Parameters).SqlValue);
            item.Cases[0].Parameters[0].SqlValue = "42";
            await Vm.RoutineBatch.TestItemAsync(item);
        }
        public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
    }
}
