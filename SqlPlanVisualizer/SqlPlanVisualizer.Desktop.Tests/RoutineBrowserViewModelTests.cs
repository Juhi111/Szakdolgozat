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
        var catalog = new Catalog();
        var session = new DatabaseSession();
        var vm = new RoutineBrowserViewModel(catalog, session);
        Assert.True(vm.CanSearch);
        await vm.SearchAsync();
        Assert.True(vm.HasStatusWarning);
        Assert.Contains("Nincs kiválasztott adatbázis-kapcsolat", vm.Status);
        Assert.Contains("Kapcsolat használata", vm.Status);
        Assert.Equal(0, catalog.DefinitionCalls);
        session.Set(new() { Database = "source", Username = "tester" }, "password");
        await vm.SearchAsync();
        Assert.False(vm.HasStatusWarning);
        Assert.Equal(1, catalog.SearchCalls);
    }

    [Fact]
    public async Task BlankSearchReadsOnlyNamesAndLimitsTheVisibleList()
    {
        var catalog = new Catalog { Sources = Enumerable.Range(1, 208).Select(i => Source(i, i > 205)).ToArray() };
        var vm = new RoutineBrowserViewModel(catalog, Session()) { SchemaFilter = " lab " };
        await vm.SearchAsync();
        Assert.Equal(200, vm.Routines.Count);
        Assert.Equal("lab", catalog.LastSchema);
        Assert.Equal(1, catalog.SearchCalls);
        Assert.Equal(0, catalog.DefinitionCalls);
        Assert.Contains("első 200", vm.Status);
    }

    [Fact]
    public async Task NamedSearchKeepsRoutinesWithoutRewritesAndLoadsOnlyTheSelection()
    {
        var source = Source(1, false);
        var catalog = new Catalog { Sources = [source] };
        var vm = new RoutineBrowserViewModel(catalog, Session()) { NameFilter = " routine_1 " };
        await vm.SearchAsync();
        Assert.Equal(source.Routine, Assert.Single(vm.Routines));
        Assert.Equal("routine_1", catalog.LastName);
        Assert.Equal(1, catalog.SearchCalls);
        Assert.Equal(0, catalog.DefinitionCalls);
        vm.SelectedRoutine = source.Routine;
        Assert.Equal(source.Definition, vm.Definition);
        Assert.Equal(1, catalog.DefinitionCalls);
        Assert.Contains("nem találtak átírható SQL-t", vm.AnalysisHint);
        Assert.False(vm.CanPrepareAnalysis);
    }

    [Fact]
    public async Task SearchDoesNotPrepareAnyRoutineRegardlessOfRewriteEligibility()
    {
        var catalog = new Catalog { Sources = [Source(1, false), Source(2, true)] };
        var vm = new RoutineBrowserViewModel(catalog, Session(), new Optimization(_ => throw new InvalidOperationException("Nem indulhat elemzés.")));
        await vm.SearchAsync();
        Assert.Equal(2, vm.Routines.Count);
        Assert.Equal(0, catalog.DefinitionCalls);
        Assert.False(vm.CanPrepareAnalysis);
    }

    [Fact]
    public async Task NamedSearchCanShowBlockedDefinitionButDoesNotOfferItForOptimization()
    {
        var source = Source(2, true);
        var catalog = new Catalog { Sources = [source] };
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
        var catalog = new Catalog { ScanReply = pending };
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
    public async Task UnreachableDatabaseReportsAHighlightedMessageWithoutPrivateDetails()
    {
        var catalog = new Catalog { Failure = new InvalidOperationException("private server details") };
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

    private sealed class Catalog : IRoutineCatalogService
    {
        public TaskCompletionSource<IReadOnlyList<RoutineSource>>? ScanReply { get; init; }
        public Exception? Failure { get; init; }
        public IReadOnlyList<RoutineSource> Sources { get; set; } = [];
        public int SearchCalls { get; private set; }
        public int DefinitionCalls { get; private set; }
        public string LastName { get; private set; } = "";
        public string LastSchema { get; private set; } = "";
        public CancellationToken LastToken { get; private set; }
        public async Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default)
        {
            SearchCalls++; LastName = name; LastSchema = schema; LastToken = token;
            if (Failure is not null) throw Failure;
            var sources = ScanReply is null ? Sources : await ScanReply.Task;
            return sources.Select(s => s.Routine).ToArray();
        }
        public Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default)
        {
            DefinitionCalls++; LastToken = token;
            return Task.FromResult(Sources.FirstOrDefault(source => source.Routine == routine)?.Definition);
        }
    }
    private sealed class Optimization(Func<RoutineSource, RoutineOptimizationPlan> prepare) : IRoutineOptimizationService
    {
        public Task<RoutineOptimizationPlan> PrepareAsync(RoutineSource source, DatabaseConnectionOptions options, string password, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(prepare(source));
        }
        public Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
            DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default)
            => throw new InvalidOperationException("A keresés nem indíthat mérést.");
        public Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions, string sourcePassword, CancellationToken token = default)
            => throw new InvalidOperationException("A keresés nem módosíthat rutint.");
    }
}
