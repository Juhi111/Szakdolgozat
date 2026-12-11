using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineBrowserViewModelTests
{
    [Fact]
    public async Task MissingConnectionLeavesSearchClickableAndReportsTheRequiredAction()
    {
        var catalog = new ScanningCatalog();
        var session = new DatabaseSession();
        var vm = new RoutineBrowserViewModel(catalog, session);
        Assert.True(vm.CanSearch);
        await vm.SearchAsync();
        Assert.True(vm.HasStatusWarning);
        Assert.Contains("Nincs kiválasztott adatbázis-kapcsolat", vm.Status);
        Assert.Contains("Kapcsolat használata", vm.Status);
        Assert.Equal(0, catalog.SearchCalls + catalog.ScanCalls + catalog.DefinitionCalls);
        session.Set(new() { Database = "source", Username = "tester" }, "password");
        await vm.SearchAsync();
        Assert.False(vm.HasStatusWarning);
        Assert.Equal(1, catalog.ScanCalls);
    }

    [Fact]
    public async Task BlankNameChecksAllDefinitionsBeforeApplyingTheDisplayLimit()
    {
        var catalog = new ScanningCatalog
        {
            Sources = Enumerable.Range(1, 205).Select(i => Source(i, false))
                .Concat(Enumerable.Range(206, 3).Select(i => Source(i, true))).ToArray()
        };
        var vm = new RoutineBrowserViewModel(catalog, Session()) { NameFilter = "  ", SchemaFilter = " lab " };
        await vm.SearchAsync();
        Assert.Equal(new uint[] { 206, 207, 208 }, vm.Routines.Select(r => r.Oid));
        Assert.Equal("lab", catalog.LastSchema);
        Assert.Equal(1, catalog.ScanCalls);
        Assert.Equal(0, catalog.SearchCalls + catalog.DefinitionCalls);
        Assert.Contains("208 rutinból 3 vizsgálatra előkészíthető", vm.Status);
        Assert.Contains("205 rutinban", vm.Status);
    }

    [Fact]
    public async Task BlankNameLimitsOnlyMatchingRoutinesAndReportsThatLimit()
    {
        var catalog = new ScanningCatalog { Sources = Enumerable.Range(1, 201).Select(i => Source(i, true)).ToArray() };
        var vm = new RoutineBrowserViewModel(catalog, Session());
        await vm.SearchAsync();
        Assert.Equal(200, vm.Routines.Count);
        Assert.Contains("201 vizsgálatra előkészíthető", vm.Status);
        Assert.Contains("első 200", vm.Status);
    }

    [Fact]
    public async Task NamedSearchKeepsRoutinesWithoutRewritesAndLoadsOnlyTheSelection()
    {
        var source = Source(1, false);
        var catalog = new ScanningCatalog { Sources = [source] };
        var vm = new RoutineBrowserViewModel(catalog, Session()) { NameFilter = " routine_1 " };
        await vm.SearchAsync();
        Assert.Equal(source.Routine, Assert.Single(vm.Routines));
        Assert.Equal("routine_1", catalog.LastName);
        Assert.Equal(1, catalog.SearchCalls);
        Assert.Equal(0, catalog.ScanCalls + catalog.DefinitionCalls);
        vm.SelectedRoutine = source.Routine;
        Assert.Equal(source.Definition, vm.Definition);
        Assert.Equal(1, catalog.DefinitionCalls);
        Assert.Contains("nem találtak átírható SQL-t", vm.AnalysisHint);
        Assert.False(vm.CanPrepareAnalysis);
    }

    [Fact]
    public async Task BlankSearchFallsBackToReadingDefinitionsWhenTheCatalogHasNoFullScan()
    {
        var catalog = new Catalog { Sources = [Source(1, false), Source(2, true)] };
        var vm = new RoutineBrowserViewModel(catalog, Session());
        await vm.SearchAsync();
        Assert.Equal((uint)2, Assert.Single(vm.Routines).Oid);
        Assert.Equal(1, catalog.SearchCalls);
        Assert.Equal(2, catalog.DefinitionCalls);
    }

    [Fact]
    public async Task BlankSearchSkipsBlockedRoutinesAndFailedDefinitionsWithoutHidingOtherCandidates()
    {
        var catalog = new ScanningCatalog { Sources = [Source(1, true), Source(2, true), Source(3, false), Source(4, true)] };
        var optimization = new Optimization(source => source.Routine.Oid switch
        {
            1 => throw new FormatException("Sérült definíció"),
            2 => new RoutineOptimizationPlanner().Prepare(source) with { CanTest = false, TestBlockReason = "A SELECT helyi változót használ." },
            _ => new RoutineOptimizationPlanner().Prepare(source)
        });
        var vm = new RoutineBrowserViewModel(catalog, Session(), optimization);
        await vm.SearchAsync();
        Assert.Equal((uint)4, Assert.Single(vm.Routines).Oid);
        Assert.Contains("1 definíciót nem sikerült feldolgozni", vm.Status);
        Assert.Contains("1 rutinnál a módosított SELECT-ek külön futtatása nem támogatott", vm.Status);
        vm.SelectedRoutine = vm.Routines[0];
        Assert.True(vm.CanPrepareAnalysis);
    }

    [Fact]
    public async Task NamedSearchCanShowBlockedDefinitionButDoesNotOfferItForOptimization()
    {
        var source = Source(2, true);
        var catalog = new ScanningCatalog { Sources = [source] };
        var optimization = new Optimization(value => new RoutineOptimizationPlanner().Prepare(value) with
        { CanTest = false, TestBlockReason = "A SELECT helyi változót használ." });
        var vm = new RoutineBrowserViewModel(catalog, Session(), optimization) { NameFilter = "routine_2" };
        await vm.SearchAsync();
        Assert.Equal(source.Routine, Assert.Single(vm.Routines));
        vm.SelectedRoutine = source.Routine;
        Assert.Equal(source.Definition, vm.Definition);
        Assert.Equal("A SELECT helyi változót használ.", vm.AnalysisHint);
        Assert.False(vm.CanPrepareAnalysis);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateScanResultsAreDiscardedAfterFilterOrConnectionChange(bool changeConnection)
    {
        var pending = new TaskCompletionSource<IReadOnlyList<RoutineSource>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var catalog = new ScanningCatalog { ScanReply = pending };
        var session = Session();
        var vm = new RoutineBrowserViewModel(catalog, session);
        var running = vm.SearchAsync();
        Assert.True(vm.IsBusy);
        if (changeConnection) { session.Clear(); vm.RefreshConnection(); }
        else vm.SchemaFilter = "other";
        Assert.True(catalog.LastToken.IsCancellationRequested);
        pending.SetResult([Source(1, true)]);
        await running;
        Assert.Empty(vm.Routines);
        Assert.Empty(vm.Definition);
        Assert.True(vm.CanSearch);
    }

    [Fact]
    public async Task CancellationDuringLocalPreparationDiscardsTheCandidates()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var catalog = new ScanningCatalog { Sources = [Source(1, true), Source(2, true)] };
        var optimization = new Optimization(source =>
        {
            started.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return new RoutineOptimizationPlanner().Prepare(source);
        });
        var vm = new RoutineBrowserViewModel(catalog, Session(), optimization);
        var running = vm.SearchAsync();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            vm.NameFilter = "changed";
        }
        finally { release.Set(); }
        await running;
        Assert.Empty(vm.Routines);
        Assert.Contains("feltételei megváltoztak", vm.Status);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task UnreachableDatabaseReportsAHighlightedMessageWithoutPrivateDetails()
    {
        var catalog = new ScanningCatalog { Failure = new InvalidOperationException("private server details") };
        var vm = new RoutineBrowserViewModel(catalog, Session());
        await vm.SearchAsync();
        Assert.True(vm.HasStatusWarning);
        Assert.Contains("elérhető-e a szerver", vm.Status);
        Assert.DoesNotContain("private", vm.Status);
        Assert.Empty(vm.Routines);
        Assert.True(vm.CanSearch);
    }

    private static DatabaseSession Session()
    {
        var session = new DatabaseSession();
        session.Set(new() { Database = "source", Username = "tester" }, "password");
        return session;
    }
    private static RoutineSource Source(int id, bool rewritable) => new(new((uint)id, "lab", "routine_" + id, "f", ""),
        $"CREATE FUNCTION lab.routine_{id}() RETURNS SETOF integer LANGUAGE sql AS $$SELECT o.id FROM lab.orders o" +
        (rewritable ? " WHERE o.status IN ('paid')" : "") + "$$");

    private class Catalog : IRoutineCatalogService
    {
        public IReadOnlyList<RoutineSource> Sources { get; set; } = [];
        public int SearchCalls { get; private set; }
        public int DefinitionCalls { get; private set; }
        public string LastName { get; private set; } = "";
        public string LastSchema { get; protected set; } = "";
        public CancellationToken LastToken { get; protected set; }
        public Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default)
        {
            SearchCalls++; LastName = name; LastSchema = schema; LastToken = token;
            return Task.FromResult<IReadOnlyList<DatabaseRoutine>>(Sources.Select(s => s.Routine).ToArray());
        }
        public Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default)
        {
            DefinitionCalls++; LastToken = token;
            return Task.FromResult(Sources.FirstOrDefault(source => source.Routine == routine)?.Definition);
        }
    }
    private sealed class ScanningCatalog : Catalog, IRoutineScanCatalogService
    {
        public int ScanCalls { get; private set; }
        public TaskCompletionSource<IReadOnlyList<RoutineSource>>? ScanReply { get; init; }
        public Exception? Failure { get; init; }
        public Task<IReadOnlyList<RoutineSource>> ListAllAsync(DatabaseConnectionOptions options, string password, string schema, CancellationToken token = default)
        {
            ScanCalls++; LastSchema = schema; LastToken = token;
            return Failure is not null ? Task.FromException<IReadOnlyList<RoutineSource>>(Failure) : ScanReply?.Task ?? Task.FromResult(Sources);
        }
    }
    private sealed class Optimization(Func<RoutineSource, RoutineOptimizationPlan> prepare) : IRoutineOptimizationService
    {
        public RoutineOptimizationPlan Prepare(RoutineSource source) => prepare(source);
        public Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
            DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default)
            => throw new InvalidOperationException("A keresés nem indíthat mérést.");
        public Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions, string sourcePassword, CancellationToken token = default)
            => throw new InvalidOperationException("A keresés nem módosíthat rutint.");
    }
}
