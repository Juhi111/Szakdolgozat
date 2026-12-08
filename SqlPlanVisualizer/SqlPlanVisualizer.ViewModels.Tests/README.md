# Portable preview ViewModel tests

This project links the actual preview ViewModel source files and their tests into a `net8.0` test assembly. It replaces only the native file chooser with a stub, so the state transitions, cancellation, snapshots and command callbacks run on Linux as well as Windows.

Run with:

```sh
dotnet test SqlPlanVisualizer/SqlPlanVisualizer.ViewModels.Tests/SqlPlanVisualizer.ViewModels.Tests.csproj -c Release
```

`SqlPlanVisualizer.Desktop.Tests` remains the Windows WPF suite. Passing this portable project does not replace the real view and binding tests.
