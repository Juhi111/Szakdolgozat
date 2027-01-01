namespace SqlPlanVisualizer.Core.Models;

public static class RewriteMeasurementPolicy
{
    public const int ShortPairs = 3;
    public const int DefaultPairs = 5;

    /// <summary>Csak a felület által támogatott rövid vagy alapértelmezett mérési sorozatot engedi elindítani.</summary>
    public static void ValidatePairs(int measurementPairs)
    {
        if (measurementPairs is not (ShortPairs or DefaultPairs))
            throw new ArgumentOutOfRangeException(nameof(measurementPairs));
    }
}
