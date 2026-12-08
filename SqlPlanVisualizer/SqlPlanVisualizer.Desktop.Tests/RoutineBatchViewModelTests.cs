using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineBatchViewModelTests
{
    private const string Definition = "CREATE FUNCTION public.demo(p_id integer) RETURNS SETOF integer LANGUAGE sql AS $$SELECT id FROM items WHERE id = p_id AND status IN ('paid')$$;";
    private static (RoutineBatchViewModel Vm, Catalog Catalog, Measurement Measurement, DatabaseSession Session) Create()
    {
        var catalog = new Catalog(); var measurement = new Measurement(); var session = new DatabaseSession();
        session.Set(new() { Host = "localhost", Database = "demo", Username = "test" }, "");
        return (new(catalog, session, null!, new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()), measurement), catalog, measurement, session);
    }

    [Fact]
    public async Task ScanNeverMeasuresAndListsPendingParameters()
    {
        var (vm, catalog, measurement, _) = Create(); await vm.ScanAsync();
        var item = Assert.Single(vm.Items); Assert.False(item.IsReady); Assert.False(vm.CanMeasureAll);
        Assert.Equal(0, measurement.Calls); Assert.Equal(0, catalog.DefinitionReads);
        item.Parameters[0].SqlValue = "42";
        Assert.True(vm.CanMeasureAll); Assert.Contains("42::int", Assert.Single(item.Cards).Suggestion.OriginalSql);
        Assert.Equal(0, measurement.Calls);
    }

    [Fact]
    public async Task ExplicitMeasureUsesPreparedSelectAndChecksSource()
    {
        var (vm, catalog, measurement, _) = Create(); await vm.ScanAsync(); vm.Items[0].Parameters[0].SqlValue = "42";
        await vm.MeasureAllAsync();
        Assert.Equal(1, catalog.DefinitionReads); Assert.Equal(1, measurement.Calls);
        Assert.Contains("42::int", measurement.Last!.OriginalSql); Assert.DoesNotContain("CREATE", measurement.Last.OriginalSql);
    }

    [Fact]
    public async Task ChangedDefinitionBlocksMeasurement()
    {
        var (vm, catalog, measurement, _) = Create(); await vm.ScanAsync(); vm.Items[0].Parameters[0].SqlValue = "42";
        catalog.Definition = Definition.Replace("'paid'", "'new'");
        await vm.MeasureAllAsync();
        Assert.Equal(0, measurement.Calls); Assert.False(vm.Items[0].IsReady); Assert.False(vm.CanMeasureAll);
        Assert.Contains("megváltozott", vm.Items[0].PreparationStatus);
    }

    [Fact]
    public async Task ChangingConnectionOrSchemaDiscardsCandidates()
    {
        var (vm, _, _, session) = Create(); await vm.ScanAsync();
        vm.SchemaFilter = "other"; Assert.Empty(vm.Items);
        await vm.ScanAsync(); Assert.Single(vm.Items);
        session.Clear(); vm.RefreshConnection(); Assert.Empty(vm.Items); Assert.False(vm.CanScan);
    }

    [Fact]
    public async Task InvalidParameterDisablesMeasurementAndNeverRunsSql()
    {
        var (vm, _, measurement, _) = Create(); await vm.ScanAsync(); var item = vm.Items[0];
        item.Parameters[0].SqlValue = "42"; Assert.True(vm.CanMeasureAll);
        item.Parameters[0].SqlValue = "42; DELETE FROM items"; Assert.False(vm.CanMeasureAll);
        await vm.MeasureAllAsync(); Assert.Equal(0, measurement.Calls);
    }

    [Fact]
    public async Task LateScanAfterSourceChangeCannotPublish()
    {
        var (vm, catalog, _, _) = Create(); catalog.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task scan = vm.ScanAsync(); vm.SchemaFilter = "changed";
        catalog.Pending.SetResult([catalog.Source]); await scan;
        Assert.Empty(vm.Items); Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task AcceptedMeasurementIsRecordedOnceAndParameterEditClearsResults()
    {
        var (vm, _, _, _) = Create(); await vm.ScanAsync(); var item = vm.Items[0]; item.Parameters[0].SqlValue = "42";
        int saved = 0, shown = 0, invalidated = 0;
        vm.RecordMeasurement = (_, _) => { saved++; return Task.CompletedTask; };
        vm.ShowComparison = _ => shown++; vm.InvalidateComparison = () => invalidated++;
        await vm.MeasureAllAsync();
        Assert.True(item.HasMeasurement); Assert.Equal(1, saved); Assert.Equal(1, shown);
        item.Parameters[0].SqlValue = "7";
        Assert.False(item.HasMeasurement); Assert.Equal(1, invalidated); Assert.Equal(1, saved);
    }

    [Fact]
    public async Task LateMeasurementAfterParameterEditIsNotPublishedOrSaved()
    {
        var (vm, _, measurement, _) = Create(); await vm.ScanAsync(); var item = vm.Items[0]; item.Parameters[0].SqlValue = "42";
        measurement.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int saved = 0; vm.RecordMeasurement = (_, _) => { saved++; return Task.CompletedTask; };
        Task work = vm.MeasureAllAsync(); Assert.Equal(1, measurement.Calls);
        item.Parameters[0].SqlValue = "7";
        measurement.Pending.SetResult(Measurement.Result(measurement.Last!)); await work;
        Assert.False(item.HasMeasurement); Assert.Equal(0, saved); Assert.False(vm.IsBusy);
    }

    private sealed class Catalog : IRoutineScanCatalogService
    {
        public string Definition { get; set; } = RoutineBatchViewModelTests.Definition;
        public RoutineSource Source => new(new(1, "public", "demo", "f", "p_id integer"), Definition);
        public int DefinitionReads { get; private set; }
        public TaskCompletionSource<IReadOnlyList<RoutineSource>>? Pending { get; set; }
        public Task<IReadOnlyList<RoutineSource>> ListAllAsync(DatabaseConnectionOptions options, string password, string schema, CancellationToken token = default) => Pending?.Task ?? Task.FromResult<IReadOnlyList<RoutineSource>>([Source]);
        public Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default) { DefinitionReads++; return Task.FromResult<string?>(Definition); }
        public Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default) => throw new InvalidOperationException("The capped search must not be used by batch scanning.");
    }
    private sealed class Measurement : IQuickOptimizationMeasurementService
    {
        public int Calls { get; private set; }
        public SqlRewriteSuggestion? Last { get; private set; }
        public TaskCompletionSource<SqlRewriteComparison>? Pending { get; set; }
        public Task<SqlRewriteComparison> MeasureAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options, string password, int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls++; Last = suggestion;
            return Pending?.Task ?? Task.FromResult(Result(suggestion));
        }
        public static SqlRewriteComparison Result(SqlRewriteSuggestion suggestion)
        {
            const string json = "[{\"Plan\":{\"Node Type\":\"Result\"}}]";
            var plan = new ExecutionPlan(1, new PlanNode { NodeType = "Result" });
            var original = new CombinedAnalysisResult(new(new SqlStatementSummary { StatementIndex = 1, StatementType = "SELECT" }, plan), [], []);
            return new(original, suggestion, plan, [], [])
            {
                Execution = new(new(ResultCheckStatus.MatchingRows, "same", 1, 1),
                    new QueryBenchmark(Enumerable.Range(1, 3).Select(i => new BenchmarkSample(i, i % 2 == 1, 2, 1))), json, json, DateTimeOffset.UtcNow)
            };
        }
    }
}
