namespace SqlPlanVisualizer.Desktop.Services;

/// <summary>A folyamat lezárása után a sorban álló állapotjelzések sem írhatják felül a végső eredményt.</summary>
public sealed class OperationProgress<T> : IProgress<T>, IDisposable
{
    private readonly object _gate = new();
    private readonly IProgress<T> _progress;
    private bool _disposed;

    /// <summary>A hívó szinkronizációs környezetében adja át a folyamatjelzéseket, amíg a művelet nincs lezárva.</summary>
    public OperationProgress(Action<T> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        _progress = new Progress<T>(value =>
        {
            lock (_gate)
                if (!_disposed) update(value);
        });
    }

    public void Report(T value) => _progress.Report(value);
    public void Dispose() { lock (_gate) _disposed = true; }
}
