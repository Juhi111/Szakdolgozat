namespace SqlPlanVisualizer.Core.Models;

public enum ResultCheckStatus { NotChecked, MatchingRows, Different, Inconclusive }

public sealed record QueryResultCheck(ResultCheckStatus Status, string Message, long? OriginalRows = null, long? SuggestedRows = null)
{
    public string Description => Message + (OriginalRows is not null ? $" Eredeti: {OriginalRows:N0} sor; javasolt: {SuggestedRows:N0} sor." : "") +
        " Az ellenőrzés az adott adatpillanatra és a PostgreSQL egyenlőségfogalmára vonatkozik; a sorrendet nem igazolja. LIMIT és változó eredményű függvények befolyásolhatják az eredményt.";
}

public sealed record BenchmarkSample(int Round, bool OriginalFirst, double OriginalMilliseconds, double SuggestedMilliseconds);

public sealed class QueryBenchmark
{
    public QueryBenchmark(IEnumerable<BenchmarkSample> samples)
    {
        var values = samples.ToArray();
        if (values.Length < 3 || values.Any(s => !double.IsFinite(s.OriginalMilliseconds) || !double.IsFinite(s.SuggestedMilliseconds) || s.OriginalMilliseconds < 0 || s.SuggestedMilliseconds < 0))
            throw new ArgumentException("Legalább három teljes, érvényes mérési pár szükséges.", nameof(samples));
        Samples = Array.AsReadOnly(values);
    }
    public IReadOnlyList<BenchmarkSample> Samples { get; }
    public double OriginalMedian => Median(Samples.Select(s => s.OriginalMilliseconds));
    public double SuggestedMedian => Median(Samples.Select(s => s.SuggestedMilliseconds));
    public string Summary => $"{Samples.Count} mérési pár mediánja: eredeti {OriginalMedian:N3} ms, javasolt {SuggestedMedian:N3} ms. " +
        (OriginalMedian > 0 && SuggestedMedian > 0 ? $"Eredeti / javasolt arány: {OriginalMedian / SuggestedMedian:N2}×." : "Nulla közeli mérésből nem számítunk arányt.");
    public string Method => "Egy bemelegítő pár után, váltogatott sorrendben futtatott EXPLAIN ANALYZE mérések, egy kapcsolaton és közös REPEATABLE READ adatpillanatban. A bemelegítés nincs a statisztikában. A terhelés és a gyorsítótár továbbra is befolyásolhatja az időket; ez nem tartós gyorsulási garancia.";
    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : sorted[middle - 1] / 2 + sorted[middle] / 2;
    }
}

public sealed record RewriteExecutionReport(QueryResultCheck ResultCheck, QueryBenchmark Benchmark,
    string OriginalPlanJson, string SuggestedPlanJson, DateTimeOffset CapturedAt);
