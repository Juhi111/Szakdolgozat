using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public class RewriteComparisonViewModelTests
{
    private static RewriteComparisonViewModel Create(FakeExplain fake, Func<bool> confirm, IDatabaseMetadataService? metadata = null, IRewriteExecutionService? execution = null)
    {
        var session = new DatabaseSession();
        session.Set(new DatabaseConnectionOptions { Host = "localhost", Database = "test", Username = "reader", Schema = "lab" }, "secret");
        var suggestion = new SqlRewriteSuggestion { MetadataRequirement = new(new("lab", "t", "x"), RewriteTypeRequirement.DateOrTimestamp), RuleId = "test", Title = "test", OriginalSql = "SELECT 1", SuggestedSql = "SELECT 2", Explanation = "test", Preconditions = "test" };
        var original = new CombinedAnalysisResult(new StatementPlanPair(new SqlStatementSummary { StatementIndex = 1 },
            new ExecutionPlan(1, new PlanNode())
            {
                Origin = new PlanOrigin
                {
                    Source = PlanSourceKind.Database,
                    SqlText = "SELECT 1",
                    StatementIndex = 1,
                    Host = "localhost",
                    Port = 5432,
                    Database = "test",
                    Username = "reader",
                    Schema = "lab"
                }
            }),
            Array.Empty<SqlAnalysisFinding>(), Array.Empty<PlanAnalysisFinding>());
        return new RewriteComparisonViewModel(original, new[] { suggestion }, session,
            new SqlRewriteComparisonService(fake, new SqlAnalysisService(Array.Empty<ISqlAnalysisRule>()), new PlanAnalysisService(Array.Empty<IPlanAnalysisRule>()), metadata, executionService: execution), confirm);
    }

    [Fact]
    public async Task DecliningActualRun_DoesNotContactDatabase()
    {
        var fake = new FakeExplain();
        var vm = Create(fake, () => false);
        await vm.FetchAsync(true);
        Assert.Equal(0, fake.Calls);
        Assert.False(vm.IsBusy);
        Assert.Null(vm.Comparison);
    }

    [Fact]
    public async Task PendingRun_PreventsSecondRunAndSelectionChange_AndCanBeCancelled()
    {
        var fake = new FakeExplain();
        var vm = Create(fake, () => true);
        var selected = vm.SelectedSuggestion;
        var running = vm.FetchAsync(false);
        Assert.True(vm.IsBusy);
        Assert.False(vm.CanExport);
        vm.SelectedSuggestion = null;
        Assert.Same(selected, vm.SelectedSuggestion);
        await vm.FetchAsync(true);
        Assert.Equal(1, fake.Calls);
        vm.Cancel();
        await running;
        Assert.False(vm.IsBusy);
        Assert.True(vm.CanStart);
        Assert.Null(vm.Comparison);
        Assert.Contains("megszakítottuk", vm.Status);
    }

    [Fact]
    public async Task SuccessfulEstimatedRun_PublishesComparisonWithoutConfirmation()
    {
        var fake = new FakeExplain();
        var vm = Create(fake, () => throw new Exception("Estimated plan must not prompt for actual execution"));
        var running = vm.FetchAsync(false);
        fake.Response.SetResult("[{\"Plan\":{\"Node Type\":\"Result\"}}]");
        await running;
        Assert.NotNull(vm.Comparison);
        Assert.True(vm.CanExport);
        Assert.NotEmpty(vm.Metrics);
        Assert.Single(vm.SuggestedRoots);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task FailedCheckDisablesRunAndRefreshingCanEnableItAgain()
    {
        var fake = new FakeExplain();
        var metadata = new FakeMetadata();
        var vm = Create(fake, () => true, metadata);
        await vm.CheckMetadataAsync();
        Assert.False(vm.CanStart);
        await vm.FetchAsync(false);
        Assert.Equal(0, fake.Calls);
        metadata.Type = "date";
        await vm.CheckMetadataAsync();
        Assert.True(vm.CanStart);
        Assert.Equal(MetadataCheckStatus.Passed, vm.MetadataCheck.Status);
        vm.SelectedSuggestion = null;
        Assert.Equal(MetadataCheckStatus.Unknown, vm.MetadataCheck.Status);
    }

    [Fact]
    public async Task RepeatedRun_ShowsFreshOriginalPlanMediansAndVerification()
    {
        var vm = Create(new FakeExplain(), () => true, execution: new FakeExecution());
        await vm.FetchAsync(true);
        Assert.True(vm.CanExport);
        Assert.Equal("Result", Assert.Single(vm.OriginalRoots).NodeType);
        Assert.Contains(vm.Metrics, m => m.Name.Contains("medián"));
        Assert.Contains(vm.Metrics, m => m.Name.Contains("Legkisebb"));
        Assert.Equal(ResultCheckStatus.Different, vm.Comparison!.Execution!.ResultCheck.Status);
        Assert.Contains("Eltérő", vm.Comparison.EquivalenceStatus);
        vm.SelectedSuggestion = null;
        Assert.NotNull(vm.Comparison);
        Assert.NotEmpty(vm.Metrics);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StepMeasurement_RequiresConfirmationAndKeepsWholeComparison(bool confirmed)
    {
        var suggestion = new SqlRewriteService(SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting.SqlRewriteRuleFactory.CreateDefault())
            .SuggestCombined("SELECT x FROM lab.t WHERE x IN (1, 1) AND y IN (2)")!;
        var options = new DatabaseConnectionOptions { Host = "localhost", Database = "test", Schema = "lab", Username = "reader" };
        var session = new DatabaseSession();
        session.Set(options, "");
        var original = new CombinedAnalysisResult(new(new()
        {
            StatementIndex = 1
        }, new(1, new())
        {
            Origin = new()
            {
                Source = PlanSourceKind.Database,
                SqlText = suggestion.OriginalSql,
                StatementIndex = 1,
                Host = options.Host,
                Port = options.Port,
                Database = options.Database,
                Schema = options.Schema,
                Username = options.Username
            }
        }), [], []);
        var vm = new RewriteComparisonViewModel(original, [suggestion], session,
            new SqlRewriteComparisonService(new FakeExplain(), new([]), new([]), executionService: new FakeExecution()), () => true, _ => confirmed);
        Assert.False(vm.CanMeasureSteps);
        await vm.FetchAsync(true);
        Assert.True(vm.CanMeasureSteps);
        var whole = vm.Comparison!.Execution;
        await vm.MeasureStepsAsync();
        Assert.Same(whole, vm.Comparison!.Execution);
        Assert.Equal(confirmed ? suggestion.AppliedSteps.Count : 0, vm.Comparison.StepMeasurements.Count);
        Assert.True(vm.CanExport);
        vm.SelectedSuggestion = null;
        Assert.False(vm.CanMeasureSteps);
        Assert.NotNull(vm.Comparison);
    }

    [Fact]
    public async Task SwitchingVariantsAndFailedRefreshPreserveResults()
    {
        var execution = new SwitchableExecution();
        var vm = Create(new FakeExplain(), () => true, execution: execution);
        var first = vm.SelectedSuggestion!;
        await vm.FetchAsync(true);
        var firstResult = vm.Comparison;
        var second = first with
        {
            SuggestedSql = "SELECT 3",
            Title = "Második"
        };
        vm.SelectedSuggestion = second;
        Assert.Same(firstResult, vm.Comparison);
        Assert.Contains("Korábbi", vm.DisplayedResultLabel);
        await vm.FetchAsync(true);
        var secondResult = vm.Comparison;
        Assert.NotSame(firstResult, secondResult);
        vm.SelectedSuggestion = first;
        Assert.Same(firstResult, vm.Comparison);
        vm.SelectedSuggestion = second;
        Assert.Same(secondResult, vm.Comparison);
        execution.Fail = true;
        await vm.FetchAsync(true);
        Assert.Same(secondResult, vm.Comparison);
        Assert.NotEmpty(vm.Metrics);
    }
    private sealed class SwitchableExecution : IRewriteExecutionService
    {
        public bool Fail
        {
            get; set;
        }
        public Task<RewriteExecutionReport> RunAsync(DatabaseConnectionOptions options, string password, string originalSql, string suggestedSql, CancellationToken cancellationToken = default)
            => Fail ? Task.FromException<RewriteExecutionReport>(new InvalidOperationException("test failure")) : new FakeExecution().RunAsync(options, password, originalSql, suggestedSql, cancellationToken);
    }

    private sealed class FakeExecution : IRewriteExecutionService
    {
        public Task<RewriteExecutionReport> RunAsync(DatabaseConnectionOptions options, string password, string originalSql, string suggestedSql, CancellationToken cancellationToken = default)
        {
            const string json = "[{\"Plan\":{\"Node Type\":\"Result\"},\"Execution Time\":2}]";
            return Task.FromResult(new RewriteExecutionReport(new(ResultCheckStatus.Different, "Eltérő sorok.", 1, 1),
                new QueryBenchmark([new(1, true, 10, 1), new(2, false, 20, 2), new(3, true, 30, 3)]), json, json, DateTimeOffset.UtcNow));
        }
    }

    private sealed class FakeMetadata : IDatabaseMetadataService
    {
        public string Type { get; set; } = "timestamptz";
        public Task<DatabaseColumnMetadata?> GetColumnAsync(DatabaseConnectionOptions options, string password, DatabaseColumnReference column, CancellationToken cancellationToken = default)
            => Task.FromResult<DatabaseColumnMetadata?>(new("lab", "t", "x", "pg_catalog", Type, Type, false, true));
    }

    private sealed class FakeExplain : IDatabaseExplainService
    {
        public int Calls
        {
            get; private set;
        }
        public TaskCompletionSource<string> Response { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Response.Task.WaitAsync(cancellationToken);
        }
        public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) =>
            GetEstimatedPlanAsync(options, password, sql, cancellationToken);
    }
}
