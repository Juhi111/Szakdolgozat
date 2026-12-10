using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>A definíciókat háttérszálon vizsgálja; mindkét rutinlista azonos szabály szerint választ találatot.</summary>
public static class RoutineOptimizationDiscovery
{
    public static Task<RoutineDiscoveryResult> PrepareAsync(IReadOnlyList<RoutineSource> sources,
        IRoutineOptimizationService service, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(service);
        token.ThrowIfCancellationRequested();
        var snapshot = sources.ToArray();
        return Task.Run(() =>
        {
            var plans = new List<RoutineOptimizationPlan>();
            var skipped = new List<RoutineOptimizationSkip>();
            int unchanged = 0, blocked = 0, invalid = 0;
            foreach (var source in snapshot)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var plan = service.Prepare(source);
                    if (!plan.HasChanges)
                    {
                        unchanged++;
                        skipped.Add(new(source.Routine.Signature, string.Join(" ", plan.Notices.DefaultIfEmpty("Nincs alkalmazható átírás."))));
                    }
                    else if (!plan.CanTest)
                    {
                        blocked++;
                        skipped.Add(new(source.Routine.Signature, plan.TestBlockReason));
                    }
                    else plans.Add(plan);
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
                {
                    invalid++;
                    skipped.Add(new(source.Routine.Signature, ex.Message));
                    DiagnosticLog.Default.Write("RoutineDiscovery.Prepare", ex);
                }
            }
            token.ThrowIfCancellationRequested();
            return new RoutineDiscoveryResult(plans.AsReadOnly(), skipped.AsReadOnly(), unchanged, blocked, invalid);
        }, token);
    }
}
