using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az ellenőrzés és az összes mérési kör egymáshoz igazított, véges időkerete.</summary>
internal sealed class RewriteMeasurementLimits
{
    internal static RewriteMeasurementLimits Default { get; } = new();
    internal const int MetadataTimeoutMilliseconds = 10_000;
    internal const int ClientGraceSeconds = 5;
    private const int MaximumResultCheckMilliseconds = 120_000, MaximumPlanMilliseconds = 60_000;

    internal RewriteMeasurementLimits(int resultCheckTimeoutMilliseconds = MaximumResultCheckMilliseconds, int planTimeoutMilliseconds = MaximumPlanMilliseconds)
    {
        if (resultCheckTimeoutMilliseconds is < 1 or > MaximumResultCheckMilliseconds)
            throw new ArgumentOutOfRangeException(nameof(resultCheckTimeoutMilliseconds));
        if (planTimeoutMilliseconds is < 1 or > MaximumPlanMilliseconds)
            throw new ArgumentOutOfRangeException(nameof(planTimeoutMilliseconds));
        ResultCheckTimeoutMilliseconds = resultCheckTimeoutMilliseconds;
        PlanTimeoutMilliseconds = planTimeoutMilliseconds;
    }

    internal int ResultCheckTimeoutMilliseconds { get; }
    internal int PlanTimeoutMilliseconds { get; }
    internal int ResultCheckCommandTimeoutSeconds => CommandTimeoutSeconds(ResultCheckTimeoutMilliseconds);
    internal int PlanCommandTimeoutSeconds => CommandTimeoutSeconds(PlanTimeoutMilliseconds);
    internal static int MetadataCommandTimeoutSeconds => CommandTimeoutSeconds(MetadataTimeoutMilliseconds);

    internal TimeSpan ExecutionTimeout(int measurementPairs)
    {
        RewriteMeasurementPolicy.ValidatePairs(measurementPairs);
        // Két oszloppróba, teljes eredményellenőrzés, két bemelegítés és minden mérési pár.
        // A kliens türelmi ideje minden parancsnál belefér; további egy perc jut az előkészítésre és lezárásra.
        return TimeSpan.FromSeconds(60 + 2 * MetadataCommandTimeoutSeconds + ResultCheckCommandTimeoutSeconds
            + (2 + 2 * measurementPairs) * PlanCommandTimeoutSeconds);
    }

    internal TimeSpan QuickWorkflowTimeout(int measurementPairs) => ExecutionTimeout(measurementPairs) + TimeSpan.FromMinutes(2);

    internal TimeSpan StepWorkflowTimeout(int measurementPairs, int stepCount)
    {
        if (stepCount < 0) throw new ArgumentOutOfRangeException(nameof(stepCount));
        return TimeSpan.FromTicks(checked(ExecutionTimeout(measurementPairs).Ticks * stepCount)) + TimeSpan.FromMinutes(1);
    }

    private static int CommandTimeoutSeconds(int milliseconds) => (int)Math.Ceiling(milliseconds / 1000d) + ClientGraceSeconds;
}
