using Xunit;
// WPF pack-resource caches are process-wide; each test owns its STA dispatcher.
// Do not load shared dictionaries concurrently from independent dispatchers.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
