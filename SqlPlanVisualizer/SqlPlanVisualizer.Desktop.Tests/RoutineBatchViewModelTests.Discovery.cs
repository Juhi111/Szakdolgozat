using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class RoutineDiscoveryViewModelTests
{
    [Fact]
    public async Task BrowserAndBatchUseTheSameCandidatesAndKeepTheReasonsForSkippedRoutines()
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = Enumerable.Range(1, 4).Select(id => RoutineWorkflowFake.Source((uint)id, "routine_" + id)).ToArray();
        var service = new DiscoveryService(source => source.Routine.Oid switch
        {
            2 => f.Service.Prepare(source) with { CanTest = false, TestBlockReason = "A SELECT helyi változót használ." },
            3 => f.Service.Prepare(source) with { Changes = [], Notices = ["Nincs alkalmazható átírás."] },
            4 => throw new FormatException("Sérült definíció."),
            _ => f.Service.Prepare(source)
        });
        var browser = new RoutineBrowserViewModel(f.Catalog, f.SourceSession, service);
        var batch = new RoutineBatchViewModel(f.Catalog, f.SourceSession, service);
        await browser.SearchAsync();
        await batch.ScanAsync();
        Assert.Equal(4, browser.Routines.Count);
        Assert.Equal(browser.Routines, batch.Candidates.Select(item => item.Routine));
        Assert.Empty(batch.Items);
        Assert.Equal(0, service.PrepareCalls);
        foreach (var candidate in batch.Candidates) candidate.IsSelected = true;
        await batch.PrepareSelectedAsync();
        Assert.Single(batch.Items);
        Assert.Equal(3, batch.Skipped.Count);
        Assert.Contains(batch.Skipped, skip => skip.Reason == "A SELECT helyi változót használ.");
        Assert.Contains(batch.Skipped, skip => skip.Reason == "Nincs alkalmazható átírás.");
        Assert.Contains(batch.Skipped, skip => skip.Reason == "Sérült definíció.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchPreparationLeavesTheCallerResponsiveAndHonorsCancellationBetweenRoutines(bool changeSchema)
    {
        var f = new RoutineWorkspaceFixture();
        f.Catalog.Sources = [f.Catalog.Source, RoutineWorkflowFake.Source(2, "second")];
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var service = new DiscoveryService(source =>
        {
            started.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Az előkészítés a hívó szálat blokkolta.");
            return f.Service.Prepare(source);
        });
        var vm = new RoutineBatchViewModel(f.Catalog, f.SourceSession, service);
        await vm.ScanAsync();
        foreach (var candidate in vm.Candidates) candidate.IsSelected = true;
        var running = vm.PrepareSelectedAsync();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(running.IsCompleted);
            Assert.True(vm.IsBusy);
            if (changeSchema) vm.SchemaFilter = "other";
            else vm.Cancel();
        }
        finally { release.Set(); }
        await running;
        Assert.Equal(1, service.PrepareCalls);
        Assert.Empty(vm.Items);
        Assert.False(vm.IsBusy);
        Assert.Contains(changeSchema ? "séma megváltozott" : "megszakadt", vm.Status);
    }

    private sealed class DiscoveryService(Func<RoutineSource, RoutineOptimizationPlan> prepare) : IRoutineOptimizationService
    {
        public int PrepareCalls { get; private set; }
        public Task<RoutineOptimizationPlan> PrepareAsync(RoutineSource source, DatabaseConnectionOptions options, string password, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            PrepareCalls++;
            return Task.FromResult(prepare(source));
        }
        public Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
            DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default)
            => throw new InvalidOperationException("A keresés nem indíthat mérést.");
        public Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions,
            string sourcePassword, CancellationToken token = default)
            => throw new InvalidOperationException("A keresés nem menthet rutint.");
    }
}
