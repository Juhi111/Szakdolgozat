namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az ellenőrzés és az összes mérési kör egymáshoz igazított, véges időkerete.</summary>
internal sealed class RewriteMeasurementLimits
{
    internal static RewriteMeasurementLimits Default { get; } = new();
    internal const int MetadataTimeoutMilliseconds = 10_000;
    internal const int ClientGraceSeconds = 5;

    internal RewriteMeasurementLimits(int resultCheckTimeoutMilliseconds = 120_000, int planTimeoutMilliseconds = 60_000)
    {
        if (resultCheckTimeoutMilliseconds is < 1 or > 120_000)
            throw new ArgumentOutOfRangeException(nameof(resultCheckTimeoutMilliseconds));
        if (planTimeoutMilliseconds is < 1 or > 60_000)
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
        if (measurementPairs is not (3 or 5)) throw new ArgumentOutOfRangeException(nameof(measurementPairs));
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
