namespace SqlPlanVisualizer.Desktop.Tests;

internal sealed class QueuedSynchronizationContext : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _pending = new();
    public override void Post(SendOrPostCallback callback, object? state) => _pending.Enqueue((callback, state));
    public void Deliver()
    {
        while (_pending.TryDequeue(out var pending)) pending.Callback(pending.State);
    }
}
