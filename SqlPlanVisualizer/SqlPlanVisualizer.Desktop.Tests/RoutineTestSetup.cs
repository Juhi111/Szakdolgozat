using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Tests;

internal static class RoutineTestSetup
{
    public static async Task LoadWithValuesAsync(this RoutineBatchViewModel workspace, RoutineSource source, IReadOnlyList<string> values)
    {
        await workspace.LoadSelectedAsync(source);
        var parameters = workspace.Items.Single().Cases[0].Parameters;
        for (int i = 0; i < Math.Min(values.Count, parameters.Count); i++) parameters[i].SqlValue = values[i];
    }
}
