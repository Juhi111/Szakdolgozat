using static SqlPlanVisualizer.Desktop.Tests.WpfTestHelpers;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed partial class PreviewIntegrationTests
{
    [Fact]
    public async Task SuggestionsUseInjectedMetadataPreparationWithoutExplainOrMeasurement()
    {
        var preparation = new Preparation();
        using var fixture = await Fixture.CreateAsync(sqlPreparation: preparation);
        await ExecuteAsync(fixture.Vm.OptimizeCommand);
        Assert.Equal(1, preparation.Calls);
        Assert.Equal("test", preparation.Options!.Database);
        Assert.NotEmpty(fixture.Vm.SuggestionCards);
        Assert.Contains("metaadat próba", fixture.Vm.StatusMessage);
        Assert.Equal(0, fixture.Measurement.Calls);
        Assert.Equal(0, fixture.Explain.ActualCalls + fixture.Explain.EstimatedCalls);
    }

    [Theory]
    [InlineData("connection")]
    [InlineData("clear")]
    [InlineData("cancel")]
    [InlineData("sql")]
    public async Task LateMetadataPreparationCannotRestoreDiscardedSuggestions(string action)
    {
        var preparation = new Preparation { Reply = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var fixture = await Fixture.CreateAsync(sqlPreparation: preparation);
        var running = ExecuteAsync(fixture.Vm.OptimizeCommand);
        await preparation.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (action == "connection") { fixture.Session.Set(new() { Database = "other", Username = "tester" }, ""); fixture.Vm.RefreshConnectionStatus(); }
        else if (action == "clear") fixture.Vm.ClearWorkspace();
        else if (action == "sql") fixture.Vm.SqlText = "SELECT 1";
        else fixture.Vm.CancelAll();
        Assert.True(preparation.Token.IsCancellationRequested);
        preparation.Reply.SetResult(Preparation.Result());
        await running;
        Assert.Empty(fixture.Vm.SuggestionCards);
        Assert.Empty(fixture.Vm.Diagnostics.Items);
        Assert.DoesNotContain("metaadat próba", fixture.Vm.StatusMessage);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoutinePreparationDoesNotOverrideNavigationOrRestoreClearedWorkspace(bool clear)
    {
        using var fixture = await Fixture.CreateAsync();
        var catalog = new RoutineWorkflowCatalog();
        var service = new AsyncRoutinePreparation();
        var vm = new QuickOptimizationViewModel(new FileDialogService(), fixture.Reader, fixture.Session, fixture.Workflow,
            new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), routineCatalog: catalog, routineScanCatalog: catalog,
            routineOptimization: service);
        vm.InputSourceTabIndex = 2;
        vm.RoutineBrowser.NameFilter = "demo";
        await vm.RoutineBrowser.SearchAsync();
        vm.RoutineBrowser.SelectedRoutine = Assert.Single(vm.RoutineBrowser.Routines);
        Assert.True(vm.RoutineBrowser.CanPrepareAnalysis);
        service.Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = ExecuteAsync(vm.OptimizeSelectedRoutineCommand);
        await service.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (clear) vm.ClearWorkspace(); else vm.SelectedScreen = Screen.Details;
        service.Reply.SetResult(new RoutineWorkflowFake().Prepare(catalog.Source));
        await running;
        Assert.Equal(clear ? Screen.Input : Screen.Details, vm.SelectedScreen);
        if (clear) { Assert.Empty(vm.RoutineBatch.Items); Assert.Contains("felület üres", vm.StatusMessage); }
        else Assert.Single(vm.RoutineBatch.Items);
        Assert.Equal(2, service.Calls);
    }

    private sealed class Preparation : ISqlRewritePreparationService
    {
        public int Calls;
        public DatabaseConnectionOptions? Options;
        public CancellationToken Token;
        public TaskCompletionSource<SqlRewritePreparationResult>? Reply;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public static SqlRewritePreparationResult Result() => new(new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()).Suggest(Sql), ["metaadat próba"]);
        public Task<SqlRewritePreparationResult> SuggestAsync(string document, SqlStatementSummary statement, DatabaseConnectionOptions options,
            string password, CancellationToken token = default)
        {
            Calls++; Options = options.Copy(); Token = token; Started.TrySetResult();
            return Reply?.Task ?? Task.FromResult(Result());
        }
    }

    private sealed class AsyncRoutinePreparation : IRoutineOptimizationService
    {
        public int Calls;
        public TaskCompletionSource<RoutineOptimizationPlan>? Reply;
        public TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public RoutineOptimizationPlan Prepare(RoutineSource source) => throw new Xunit.Sdk.XunitException("Az aktív felületnek az aszinkron előkészítést kell használnia.");
        public Task<RoutineOptimizationPlan> PrepareAsync(RoutineSource source, DatabaseConnectionOptions options, string password, CancellationToken token = default)
        {
            Calls++;
            if (Reply is not null) Started.TrySetResult();
            return Reply?.Task ?? Task.FromResult(new RoutineWorkflowFake().Prepare(source));
        }
        public Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
            DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default)
            => throw new Xunit.Sdk.XunitException("Az előkészítés nem indíthat mérést.");
        public Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions,
            string sourcePassword, CancellationToken token = default) => throw new Xunit.Sdk.XunitException("Az előkészítés nem menthet.");
    }
}
