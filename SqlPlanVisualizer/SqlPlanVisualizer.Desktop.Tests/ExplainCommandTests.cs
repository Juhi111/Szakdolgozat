using System.Windows.Input;
using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class ExplainCommandTests
{
    private const string PlanJson = """
        [{"Plan":{"Node Type":"Result","Plan Rows":1,"Actual Rows":1,"Actual Loops":1,"Actual Total Time":0.1}}]
        """;

    [Fact]
    public async Task EmptyInputDoesNotReportSuccessfulAnalysis()
    {
        var service = new FakeExplainService();
        var vm = new MainViewModel(AppSettingsLoader.Load(), new DatabaseSession(), service);
        await ExecuteAsync(vm.AnalyzeCommand);
        Assert.Contains("Tölts be", vm.StatusMessage);
        Assert.False(vm.CanCreateSummary);
        Assert.False(vm.CanReopenSummary);
        Assert.Equal(0, service.Calls);
    }

    [Fact]
    public async Task SqlOnlyFileModeExplainsMissingPlanWithoutEnablingSummary()
    {
        var service = new FakeExplainService();
        var vm = new MainViewModel(AppSettingsLoader.Load(), new DatabaseSession(), service) { SqlText = "SELECT * FROM customers;", AnalysisMode = 0 };
        await ExecuteAsync(vm.AnalyzeCommand);
        Assert.NotEmpty(vm.Suggestions);
        Assert.False(vm.CanCreateSummary);
        Assert.Contains("EXPLAIN JSON", vm.InputGuidance);
        Assert.DoesNotContain("Javaslatok fülön", vm.StatusMessage);
        Assert.Equal(0, service.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchCommand_RoutesToRequestedModeAndLoadsWithoutAnalysis(bool actual)
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        var command = actual ? vm.FetchActualPlanCommand : vm.FetchEstimatedPlanCommand;
        Task completion = ExecuteAsync(command);

        Assert.True(vm.IsFetchingExplain);
        Assert.False(vm.CanFetchExplain);
        Assert.Equal(actual, service.Actual);
        Assert.Equal("SELECT 1", service.Sql!.Trim().TrimEnd(';'));
        // A másik parancs nem indíthat újabb kérést.
        (actual ? vm.FetchEstimatedPlanCommand : vm.FetchActualPlanCommand).Execute(null);
        Assert.Equal(1, service.Calls);

        service.Response.SetResult(PlanJson);
        await completion;

        Assert.Equal("Result", Assert.Single(vm.PlanRoots).NodeType);
        Assert.Empty(vm.PlanSuggestions);
        Assert.Empty(vm.PlansForSummary);
        Assert.Empty(vm.Suggestions);
        Assert.False(vm.IsFetchingExplain);
        Assert.True(vm.CanFetchExplain);
    }

    [Fact]
    public async Task FailedRequest_ShowsSqlStateAndPreservesPreviousPlan()
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        var original = new SqlPlanVisualizer.Core.Models.PlanNode { NodeType = "Result" };
        vm.PlanRoots.Add(original);
        Task completion = ExecuteAsync(vm.FetchActualPlanCommand);
        service.Response.SetException(new PostgresException("relation does not exist", "ERROR", "ERROR", "42P01"));
        await completion;
        Assert.Same(original, Assert.Single(vm.PlanRoots));
        Assert.Contains("42P01", vm.StatusMessage);
        Assert.DoesNotContain("relation does not exist", vm.StatusMessage);
        Assert.True(vm.CanFetchExplain);
    }

    [Fact]
    public async Task ChangedSql_DiscardsPendingPlan()
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        Task completion = ExecuteAsync(vm.FetchActualPlanCommand);
        vm.SqlText = "SELECT 2;";
        service.Response.SetResult(PlanJson);
        await completion;
        Assert.Empty(vm.PlanRoots);
        Assert.Contains("nem töltöttük be", vm.StatusMessage);
        Assert.True(vm.CanFetchExplain);
    }

    [Fact]
    public async Task MissingConnection_ReportsReasonWithoutCallingService()
    {
        var service = new FakeExplainService();
        var vm = new MainViewModel(AppSettingsLoader.Load(), new DatabaseSession(), service) { SqlText = "SELECT 1;" };
        await ExecuteAsync(vm.FetchActualPlanCommand);
        Assert.Equal(0, service.Calls);
        Assert.Contains("válassz adatbázis-kapcsolatot", vm.StatusMessage);
    }

    [Fact]
    public async Task DatabasePlan_AutoPairsAfterAnalysis_AndRejectsAnotherStatement()
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        vm.SqlText = "SELECT 1; SELECT 2;";
        await AnalyzeLoadedForTest(vm);
        vm.SelectedSummaryStatement = vm.StatementsForSummary[1];
        Task request = ExecuteAsync(vm.FetchActualPlanCommand);
        service.Response.SetResult(PlanJson);
        await request;
        Assert.Empty(vm.PlansForSummary); // A lekérés önmagában nem indíthat elemzést vagy párosítást.
        Assert.Single(vm.PlanRoots);
        await AnalyzeLoadedForTest(vm);
        Assert.Equal(2, vm.SelectedSummaryStatement!.StatementIndex);
        Assert.Equal(2, vm.SelectedSummaryPlan!.Origin!.StatementIndex);
        Assert.Contains("SELECT 2", vm.SelectedSummaryPlan.Origin.SqlText);
        Assert.Contains("Automatikusan párosítva", vm.SummaryStatus);

        vm.SelectedSummaryStatement = vm.StatementsForSummary[0];
        await ExecuteAsync(vm.CreateSummaryCommand); // A kérést még a WPF-ablak megnyitása előtt el kell utasítani.
        Assert.Null(vm.SelectedSummaryPlan);
        Assert.DoesNotContain("Automatikusan párosítva", vm.SummaryStatus);

        await AnalyzeLoadedForTest(vm);
        Assert.Equal(1, vm.SelectedSummaryStatement!.StatementIndex);
        Assert.Null(vm.SelectedSummaryPlan);
        Assert.DoesNotContain("Automatikusan párosítva", vm.SummaryStatus);
        vm.SqlText = "SELECT 3;";
        Assert.DoesNotContain("Automatikusan párosítva", vm.SummaryStatus);
        await AnalyzeLoadedForTest(vm);
        Assert.Equal(1, vm.SelectedSummaryStatement!.StatementIndex);
        Assert.Null(vm.SelectedSummaryPlan);
        Assert.DoesNotContain("Automatikusan párosítva", vm.SummaryStatus);
    }

    [Fact]
    public async Task Capture_KeepsConnectionSnapshotWhenSessionChanges()
    {
        var service = new FakeExplainService();
        var session = new DatabaseSession();
        var options = new DatabaseConnectionOptions { Database = "original", Username = "tester", Schema = "lab" };
        session.Set(options, "secret");
        var vm = new MainViewModel(AppSettingsLoader.Load(), session, service) { SqlText = "SELECT 1;" };
        Task request = ExecuteAsync(vm.FetchEstimatedPlanCommand);
        options.Database = "other";
        session.Set(options, "other-secret");
        service.Response.SetResult(PlanJson);
        await request;
        await AnalyzeLoadedForTest(vm);
        var source = vm.SelectedSummaryPlan!.Origin!;
        Assert.Equal("original", source.Database);
        Assert.Equal("lab", source.Schema);
        Assert.Equal(SqlPlanVisualizer.Core.Models.PlanCaptureMode.Estimated, source.Mode);
        Assert.Contains("Automatikusan párosítva", vm.SummaryStatus);
    }


    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task OneClickAnalysis_RoutesModeAndStopsOnFailedPlan(int mode, bool actual)
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        vm.AnalysisMode = mode;
        await vm.PrepareSqlAsync();
        var completion = ExecuteAsync(vm.AnalyzeCommand);
        Assert.True(vm.IsAnalyzing);
        Assert.Equal(actual, service.Actual);
        Assert.False(vm.CanChooseAnalysisMode);
        service.Response.SetException(new PostgresException("test failure", "ERROR", "ERROR", "42P01"));
        await completion;
        Assert.Empty(vm.PlanRoots);
        Assert.Empty(vm.PlansForSummary);
        Assert.False(vm.IsAnalyzing);
    }

    [Fact]
    public async Task FileAnalysis_DoesNotExecuteSqlEvenWithConnection()
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        vm.IsOffline = true;
        await ExecuteAsync(vm.AnalyzeCommand);
        Assert.Equal(0, service.Calls);
        Assert.Single(vm.StatementsForSummary);
    }

    [Fact]
    public async Task OneClickAnalysis_DiscardsPlanAfterSqlChanges()
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        vm.AnalysisMode = 1;
        await vm.PrepareSqlAsync();
        var completion = ExecuteAsync(vm.AnalyzeCommand);
        vm.SqlText = "SELECT 2";
        service.Response.SetResult(PlanJson);
        await completion;
        Assert.Empty(vm.PlanRoots);
        Assert.Empty(vm.PlansForSummary);
        Assert.False(vm.IsAnalyzing);
    }

    [Fact]
    public async Task LocalPreparation_PopulatesStatementsWithoutDatabaseAndPreservesSelection()
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        vm.IsOffline = true;
        vm.SqlText = "SELECT * FROM customers; SELECT 2;";
        await Task.WhenAll(vm.PrepareSqlAsync(), vm.PrepareSqlAsync());
        Assert.Equal(2, vm.StatementsForSummary.Count);
        Assert.Single(vm.Suggestions);
        Assert.Equal(0, service.Calls);
        var second = vm.StatementsForSummary[1];
        vm.SelectedSummaryStatement = second;
        await ExecuteAsync(vm.AnalyzeCommand);
        Assert.Same(second, vm.SelectedSummaryStatement);
        Assert.Equal(0, service.Calls);
    }

    [Fact]
    public async Task LocalPreparation_RejectsStaleResultsAndInvalidatesEditedDocument()
    {
        var vm = Create(new FakeExplainService());
        vm.SqlText = "SELECT * FROM customers;";
        var old = vm.PrepareSqlAsync();
        vm.SqlText = "SELECT 2; SELECT 3;";
        await Task.WhenAll(old, vm.PrepareSqlAsync());
        Assert.Equal(2, vm.StatementsForSummary.Count);
        Assert.Empty(vm.Suggestions);
        vm.SqlText = "SELECT FROM";
        Assert.Empty(vm.StatementsForSummary);
        await vm.PrepareSqlAsync();
        Assert.Empty(vm.StatementsForSummary);
        Assert.Contains("Hiba", vm.StatusMessage);
    }

    [Fact]
    public void PlanSelector_IsOnlyNeededForMultipleImportedPlans()
    {
        var vm = Create(new FakeExplainService());
        var root = new SqlPlanVisualizer.Core.Models.PlanNode { NodeType = "Result" };
        vm.PlansForSummary.Add(new(1, root));
        Assert.False(vm.ShowPlanSelector);
        vm.PlansForSummary.Add(new(2, root));
        Assert.True(vm.ShowPlanSelector);
        vm.PlansForSummary.Clear();
        vm.PlansForSummary.Add(new(1, root)
        {
            Origin = new()
            {
                Source = SqlPlanVisualizer.Core.Models.PlanSourceKind.Database
            }
        });
        Assert.False(vm.ShowPlanSelector);
    }

    [Fact]
    public async Task FileAnalysis_WorksWithoutConfiguredConnection()
    {
        var service = new FakeExplainService();
        var vm = new MainViewModel(AppSettingsLoader.Load(), new DatabaseSession(), service) { SqlText = "SELECT 1; SELECT 2;", IsOffline = true };
        await ExecuteAsync(vm.AnalyzeCommand);
        Assert.Equal(2, vm.StatementsForSummary.Count);
        Assert.Equal(0, service.Calls);
        Assert.False(vm.IsAnalyzing);
    }

    [Fact]
    public async Task SqlFileLoading_UsesInjectedReaderAndPreparesStatements()
    {
        var reader = new MemoryReader();
        var dependencies = MainViewModelDependencies.Create(AppSettingsLoader.Load()) with
        {
            TextReader = reader,
            FileDialogs = new MemoryDialogs()
        };
        var vm = new MainViewModel(new DatabaseSession(), new FakeExplainService(), dependencies);
        await ExecuteAsync(vm.OpenSqlCommand);
        Assert.Equal("memory.sql", reader.Path);
        Assert.Equal(2, vm.StatementsForSummary.Count);
        Assert.Contains("SELECT 2", vm.SqlText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StandaloneJson_OpensPlanSummaryWithoutSqlOrDatabase(bool measured)
    {
        var windows = new RecordingWindows();
        string json = measured ? PlanJson : "[{\"Plan\":{\"Node Type\":\"Result\",\"Plan Rows\":1,\"Total Cost\":0.01}}]";
        var dependencies = MainViewModelDependencies.Create(AppSettingsLoader.Load()) with
        {
            TextReader = new JsonReader(json),
            FileDialogs = new JsonDialogs(),
            SummaryWindows = windows
        };
        var service = new FakeExplainService();
        var vm = new MainViewModel(new DatabaseSession(), service, dependencies) { IsOffline = true };
        await ExecuteAsync(vm.OpenJsonCommand);
        await ExecuteAsync(vm.AnalyzeCommand);
        Assert.NotNull(windows.Result);
        Assert.Equal(0, windows.Result!.Pair.Statement.StatementIndex);
        Assert.Empty(windows.Result.SqlFindings);
        Assert.Equal(0, service.Calls);
        if (!measured)
            Assert.Null(windows.Result.Pair.Plan.Root.ActualTotalTime);
    }
    private sealed class JsonReader(string json) : ITextFileReader
    {
        public Task<string> ReadAsync(string path) => Task.FromResult(json);
    }
    private sealed class JsonDialogs : IInputFileDialogService
    {
        public string? SelectSqlFile() => null; public string? SelectJsonFile() => "plan.json";
    }
    private sealed class RecordingWindows : IAnalysisSummaryWindowService
    {
        public bool ConfirmFilePair(int statementIndex, int planIndex) => true;
        public SqlPlanVisualizer.Core.Models.CombinedAnalysisResult? Result
        {
            get; private set;
        }
        public void Show(SqlPlanVisualizer.Core.Models.CombinedAnalysisResult result, string? analyzedSql = null, DatabaseSession? session = null, SqlPlanVisualizer.Infrastructure.PostgreSql.SqlRewriteComparisonService? comparisonService = null, SqlPlanVisualizer.Core.Analysis.SqlAnalysisService? sqlAnalysis = null) => Result = result;
    }

    private sealed class MemoryReader : ITextFileReader
    {
        public string? Path
        {
            get; private set;
        }
        public Task<string> ReadAsync(string path)
        {
            Path = path;
            return Task.FromResult("SELECT 1; SELECT 2;");
        }
    }

    private sealed class MemoryDialogs : IInputFileDialogService
    {
        public string? SelectSqlFile() => "memory.sql";
        public string? SelectJsonFile() => null;
    }

    [Fact]
    public void SummaryButton_IsAvailableOnlyForFileMode_AndNotifiesOnModeChanges()
    {
        var vm = Create(new FakeExplainService());
        var changes = new List<string?>();
        vm.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.False(vm.ShowSummaryButton);
        Assert.Equal(2, vm.AnalysisMode);
        vm.AnalysisMode = 1;
        Assert.False(vm.ShowSummaryButton);
        Assert.Contains(nameof(vm.ShowSummaryButton), changes);
        Assert.Contains("automatikusan", vm.PairingInstruction);
        vm.AnalysisMode = 2;
        Assert.False(vm.ShowSummaryButton);
        vm.AnalysisMode = 0;
        Assert.True(vm.ShowSummaryButton);
    }

    private static MainViewModel Create(FakeExplainService service)
    {
        var session = new DatabaseSession();
        session.Set(new DatabaseConnectionOptions { Database = "test", Username = "tester" }, "test-only-password");
        return new MainViewModel(AppSettingsLoader.Load(), session, service) { SqlText = "SELECT 1;" };
    }

    private static Task AnalyzeLoadedForTest(MainViewModel vm) => (Task)typeof(MainViewModel).GetMethod("AnalyzeLoadedAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(vm, null)!;

    [Fact]
    public async Task OfflineBlocksExplicitDatabaseCommandsAndSwitchClearsPlans()
    {
        var service = new FakeExplainService();
        var vm = Create(service);
        Assert.Equal(2, vm.AnalysisMode);
        vm.EstimatedOnly = true;
        Assert.Equal(1, vm.AnalysisMode);
        vm.PlansForSummary.Add(new(1, new()));
        vm.IsOffline = true;
        Assert.Empty(vm.PlansForSummary);
        Assert.False(vm.CanFetchExplain);
        await ExecuteAsync(vm.FetchActualPlanCommand);
        await ExecuteAsync(vm.FetchEstimatedPlanCommand);
        Assert.Equal(0, service.Calls);
        vm.MainPanelIndex = 1;
        vm.IsOnline = true;
        Assert.Equal(0, vm.MainPanelIndex);
        Assert.Equal(1, vm.AnalysisMode);
        Assert.Contains("SELECT 1", vm.SqlText);
    }

    [Fact]
    public async Task OfflineSummaryCannotUseConfiguredSessionOrAutoReview()
    {
        var windows = new RecordingWindows();
        var service = new FakeExplainService();
        var session = new DatabaseSession();
        session.Set(new()
        {
            Database = "test",
            Username = "test"
        }, "");
        var dependencies = MainViewModelDependencies.Create(AppSettingsLoader.Load()) with
        {
            TextReader = new JsonReader(PlanJson),
            FileDialogs = new JsonDialogs(),
            SummaryWindows = windows
        };
        var vm = new MainViewModel(session, service, dependencies) { IsOffline = true, GeneralDatabaseReviewEnabled = true };
        await ExecuteAsync(vm.OpenJsonCommand);
        await ExecuteAsync(vm.AnalyzeCommand);
        Assert.True(windows.Result!.IsOffline);
        Assert.False(windows.Result.GeneralReviewRequested);
        var resultVm = new AnalysisSummaryViewModel(windows.Result, session: session);
        Assert.Null(resultVm.RewriteComparison);
        await resultVm.DatabaseReview.LoadAsync();
        Assert.Null(resultVm.DatabaseReview.Report);
        Assert.Equal(0, service.Calls);
    }

    [Fact]
    public async Task OfflineSqlAndJsonDoNotCreateDatabaseComparisonEvenWithAutoReviewEnabled()
    {
        var windows = new RecordingWindows();
        var service = new FakeExplainService();
        var session = new DatabaseSession();
        session.Set(new()
        {
            Database = "test",
            Username = "test"
        }, "");
        var dependencies = MainViewModelDependencies.Create(AppSettingsLoader.Load()) with
        {
            TextReader = new JsonReader(PlanJson),
            FileDialogs = new JsonDialogs(),
            SummaryWindows = windows,
            CreateComparison = (_, _) => throw new Exception("Offline must not create database services")
        };
        var vm = new MainViewModel(session, service, dependencies) { IsOffline = true, SqlText = "SELECT 1", GeneralDatabaseReviewEnabled = true };
        await ExecuteAsync(vm.OpenJsonCommand);
        await ExecuteAsync(vm.AnalyzeCommand);
        Assert.NotNull(windows.Result);
        Assert.True(windows.Result!.IsOffline);
        Assert.False(windows.Result.GeneralReviewRequested);
        Assert.Null(windows.Result.DatabaseMetadata);
        Assert.Equal(0, service.Calls);
    }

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
        return completion.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class FakeExplainService : IDatabaseExplainService
    {
        public TaskCompletionSource<string> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Actual
        {
            get; private set;
        }
        public string? Sql
        {
            get; private set;
        }
        public int Calls
        {
            get; private set;
        }
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) => Fetch(false, sql);
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) => Fetch(true, sql);
        private Task<string> Fetch(bool actual, string sql)
        {
            Calls++;
            Actual = actual;
            Sql = sql;
            return Response.Task;
        }
    }
}
