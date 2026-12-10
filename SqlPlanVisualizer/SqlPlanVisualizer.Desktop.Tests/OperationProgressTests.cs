using SqlPlanVisualizer.Desktop.Services;
using Xunit;

namespace SqlPlanVisualizer.Desktop.Tests;

public sealed class OperationProgressTests
{
    [Fact]
    public void UpdatesUseTheCapturedContextAndDisposedOperationsIgnoreQueuedMessages()
    {
        var context = new QueuedContext();
        var updates = new List<string>();
        var previous = SynchronizationContext.Current;
        OperationProgress<string> progress;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            progress = new(updates.Add);
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        progress.Report("folyamatban");
        Assert.Empty(updates);
        context.Deliver();
        Assert.Equal(new[] { "folyamatban" }, updates);
        progress.Report("későn érkezett");
        progress.Dispose();
        progress.Dispose();
        progress.Report("már lezárva");
        context.Deliver();
        Assert.Equal(new[] { "folyamatban" }, updates);
    }

    [Fact]
    public async Task ExceptionClosesProgressBeforePublishingTheError()
    {
        var context = new QueuedContext();
        string status = "indul";
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                using var progress = new OperationProgress<string>(value => status = value);
                progress.Report("folyamatban");
                await Task.FromException(new InvalidOperationException("hiba"));
            }
            catch (InvalidOperationException ex) { status = ex.Message; }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        context.Deliver();
        Assert.Equal("hiba", status);
    }

    [Fact]
    public void AHandlerMayCloseItsOwnOperationWithoutAcceptingLaterUpdates()
    {
        var context = new QueuedContext();
        var previous = SynchronizationContext.Current;
        int received = 0;
        OperationProgress<int>? progress = null;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            progress = new(_ => { received++; progress!.Dispose(); });
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        progress.Report(1);
        progress.Report(2);
        context.Deliver();
        Assert.Equal(1, received);
    }

    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _pending = new();
        public override void Post(SendOrPostCallback callback, object? state) => _pending.Enqueue((callback, state));
        public void Deliver() { while (_pending.TryDequeue(out var pending)) pending.Callback(pending.State); }
    }
}
