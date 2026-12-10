namespace SqlPlanVisualizer.Core.Models;

public enum ResultCheckStatus
{
    NotChecked, MatchingRows, Different, Inconclusive
}

public sealed record QueryResultCheck(ResultCheckStatus Status, string Message, long? OriginalRows = null, long? SuggestedRows = null)
{
    public bool BothEmpty => OriginalRows == 0 && SuggestedRows == 0;
    public string Description => (BothEmpty
        ? "Mindkét lekérdezés üres eredményt adott. Teszteld olyan feltételekkel is, amelyek találatot adnak."
        : Message + (OriginalRows is not null ? $" Eredeti: {OriginalRows:N0} sor; javasolt: {SuggestedRows:N0} sor." : "")) +
        " Az ellenőrzés a mostani adatokra vonatkozik, a sorok sorrendjét nem vizsgálja. " +
        "Véletlen vagy változó értékek (például random()), illetve nem egyértelmű sorrenddel használt LIMIT esetén két helyes futtatás eredménye is eltérhet; ez önmagában nem bizonyít hibás átírást.";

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
    public IReadOnlyList<BenchmarkSample> Samples
    {
        get;
    }
    public double OriginalMedian => Median(Samples.Select(s => s.OriginalMilliseconds));
    public double SuggestedMedian => Median(Samples.Select(s => s.SuggestedMilliseconds));
    public string Summary => (Samples.Count == 3 ? "Gyors próba — előzetes eredmény. " : "") + $"{Samples.Count} mérési pár mediánja: eredeti {OriginalMedian:N3} ms, javasolt {SuggestedMedian:N3} ms. " +
        (OriginalMedian > 0 && SuggestedMedian > 0 ? $"Eredeti / javasolt arány: {OriginalMedian / SuggestedMedian:N2}×." : "Nulla közeli mérésből nem számítunk arányt.");
    /// <summary>A tervnézet rövid összegzése; a mérési módszer és a teljes értékelés külön megmarad.</summary>
    public string BriefAssessment(QueryResultCheck check, bool experimental = false)
    {
        if (check.BothEmpty)
            return (experimental ? "Kísérleti SQL. " : "") + "Mindkét eredmény üres. Próbálj találatot adó tesztértékeket; ebből még nem állapítunk meg gyorsulást.";
        string correctness = check.Status == ResultCheckStatus.Different ? "Az eredmények eltérnek; előbb tisztázd az okát. "
            : check.Status != ResultCheckStatus.MatchingRows ? "Még nem igazolt, hogy ugyanazt az eredményt kapod. " : "";
        if (experimental)
            correctness = "Kísérleti SQL. " + (correctness.Length == 0 ? "Ellenőrizd, hogy a kívánt feladatot oldja-e meg. " : correctness);
        if (OriginalMedian <= 0 || SuggestedMedian <= 0)
            return correctness + "Az idők túl közel vannak a nullához, így nem hasonlítjuk össze őket.";
        double percent = (SuggestedMedian / OriginalMedian - 1) * 100;
        if (!double.IsFinite(percent))
            return correctness + "Ezekből az időadatokból nem számítható megbízható arány.";
        string times = $"{OriginalMedian:N3} → {SuggestedMedian:N3} ms";
        bool overlap = Samples.Min(s => s.OriginalMilliseconds) <= Samples.Max(s => s.SuggestedMilliseconds) &&
            Samples.Min(s => s.SuggestedMilliseconds) <= Samples.Max(s => s.OriginalMilliseconds);
        string change = Math.Round(Math.Abs(percent), 1) == 0 ? $"A két SQL most közel ugyanannyi ideig futott: {times}."
            : Math.Abs(percent) < 5 || overlap ? $"A mérések alapján nincs egyértelmű különbség: {times}. Érdemes újramérni."
            : $"Most a javasolt SQL {Math.Abs(percent):N1}%-kal {(percent > 0 ? "hosszabb" : "rövidebb")} ideig futott: {times}.";
        if (Math.Max(OriginalMedian, SuggestedMedian) < 1)
            change += " Mindkét futás 1 ms alatti; a különbség időben nagyon kicsi.";
        else if (Samples.Count == 3)
            change += " Ez egy gyors próba eredménye.";
        return correctness + change;
    }
    public string Assess(QueryResultCheck check, string baselineName = "eredeti változat")
    {
        if (check.BothEmpty)
            return "Mindkét eredmény üres; az átírás érdemi helyessége és gyorsulása ebből nem ítélhető meg. Próbálj találatot adó tesztértékeket.";
        string correctness = check.Status == ResultCheckStatus.Different ? "Az eredmények eltértek. Az eltérés okának tisztázásáig az átírás használata nem javasolt; változó eredményű lekérdezésnél az eltérés önmagában nem bizonyít hibát. "
            : check.Status != ResultCheckStatus.MatchingRows ? "Az eredményegyezés nincs igazolva; az átírás helyességéről nem dönthetünk. " : "";
        if (OriginalMedian <= 0 || SuggestedMedian <= 0)
            return correctness + "A nulla közeli időkből nem adunk teljesítményjavaslatot.";
        double percent = (SuggestedMedian / OriginalMedian - 1) * 100;
        if (!double.IsFinite(percent))
            return correctness + "A futásidők aránya nem értékelhető.";
        string change = Math.Round(Math.Abs(percent), 1) == 0 ? "A két változat mért teljesítménye lényegében azonos. " : $"A javasolt változat futási ideje ebben a mérésben {Math.Abs(percent):N1}%-kal {(percent > 0 ? "nőtt" : "csökkent")}. ";
        change += $"{Samples.Count} mérési pár alapján a medián futásidő: {OriginalMedian:N3} → {SuggestedMedian:N3} ms; különbség: {Math.Abs(SuggestedMedian - OriginalMedian):N3} ms. ";
        if (Math.Max(OriginalMedian, SuggestedMedian) < 1)
            change += "Mindkét futás egy ezredmásodpercnél rövidebb; a százalékos eltérés gyakorlati jelentősége a használattól függ. ";
        bool overlap = Samples.Min(s => s.OriginalMilliseconds) <= Samples.Max(s => s.SuggestedMilliseconds) &&
            Samples.Min(s => s.SuggestedMilliseconds) <= Samples.Max(s => s.OriginalMilliseconds);
        if (Math.Abs(percent) < 5 || overlap)
            return correctness + change + "A különbség kicsi vagy a mérési tartományok átfednek; nincs egyértelmű teljesítményelőny. Érdemes újramérni.";
        if (check.Status != ResultCheckStatus.MatchingRows)
            return correctness + change;
        return change + (percent > 0 ? $"Teljesítmény alapján az {baselineName} megtartása javasolt."
            : "Az ellenőrzött adatokon a javasolt változat kedvezőbbnek bizonyult. Más adatokkal és terheléssel is ellenőrizd.");
    }
    public string Method => (Samples.Count == 3 ? "Gyors próba: 3 mérési pár. Végleges következtetés előtt ismételd meg 5 párral. " : "") + "Egy bemelegítő pár után, váltogatott sorrendben futtatott EXPLAIN ANALYZE mérések, egy kapcsolaton és közös REPEATABLE READ adatpillanatban. A bemelegítés nincs a statisztikában. A terhelés és a gyorsítótár továbbra is befolyásolhatja az időket; ez nem tartós gyorsulási garancia.";
    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : sorted[middle - 1] / 2 + sorted[middle] / 2;
    }
}

public sealed record RewriteExecutionReport(QueryResultCheck ResultCheck, QueryBenchmark Benchmark,
    string OriginalPlanJson, string SuggestedPlanJson, DateTimeOffset CapturedAt);

/// <summary>Egy lépés hozzáadásának mért hatása az előző, már átírt változathoz képest.</summary>
public sealed record RewriteStepMeasurement(int Index, string Title, string BeforeSql, string AfterSql, RewriteExecutionReport Execution)
{
    public double BeforeMedian => Execution.Benchmark.OriginalMedian;
    public double AfterMedian => Execution.Benchmark.SuggestedMedian;
    public string Assessment => Execution.Benchmark.Assess(Execution.ResultCheck, "előző változat");
    public string DisplayTitle => $"{Index}. {Title}";
    public string ResultStatus => Execution.ResultCheck.Description;
}
