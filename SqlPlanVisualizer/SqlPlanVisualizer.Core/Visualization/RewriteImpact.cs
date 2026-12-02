using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Visualization;

public sealed record RewriteImpact(RewriteStepMeasurement Step, double SavedMilliseconds, double? SavedPercent, bool Checked)
{
    public double BarWidth
    {
        get; init;
    }
    public bool IsReduction => SavedMilliseconds >= 0;
    public string ChangeLabel => $"{(IsReduction ? "−" : "+")}{Math.Abs(SavedMilliseconds):N3} ms";
    public string Title => $"{Step.Index}. {Step.Title}";
    public string Description => $"{Step.BeforeMedian:N3} → {Step.AfterMedian:N3} ms; " +
        (SavedMilliseconds >= 0 ? $"{SavedMilliseconds:N3} ms csökkenés" : $"{-SavedMilliseconds:N3} ms növekedés") +
        (SavedPercent is double percent ? $" ({Math.Abs(percent):N1}%). " : ". ") +
        (Checked ? "A vizsgált eredménysorok egyeztek. " : "Az eredményegyezés nem igazolt, vagy mindkét eredmény üres. ") + Step.Assessment;
    public static IReadOnlyList<RewriteImpact> Create(IEnumerable<RewriteStepMeasurement> steps)
    {
        var impacts = steps.Select(step => new RewriteImpact(step, step.BeforeMedian - step.AfterMedian,
            step.BeforeMedian > 0 ? (1 - step.AfterMedian / step.BeforeMedian) * 100 : null,
            step.Execution.ResultCheck.Status == ResultCheckStatus.MatchingRows && !step.Execution.ResultCheck.BothEmpty)).OrderByDescending(i => i.SavedMilliseconds).ToArray();
        double scale = impacts.Select(i => Math.Abs(i.SavedMilliseconds)).DefaultIfEmpty(0).Max();
        return impacts.Select(i => i with { BarWidth = scale > 0 ? Math.Abs(i.SavedMilliseconds) / scale * 200 : 0 }).ToArray();
    }
    public static string Summary(IEnumerable<RewriteStepMeasurement> steps)
    {
        var impacts = Create(steps);
        if (impacts.Count == 0)
            return "Még nincs módosításonkénti mérés. A ‘Módosítások külön mérése’ gombbal vizsgálhatod meg, melyik lépés mennyit változtatott az előző változathoz képest.";
        var best = impacts.FirstOrDefault(i => i.Checked && i.SavedMilliseconds > 0);
        return (best is null ? "Nincs ellenőrzött, nem üres eredményű lépés, amely mért időcsökkenést mutatott. " :
            $"A legnagyobb mért mediáncsökkenés: {best.Title} – {best.SavedMilliseconds:N3} ms az előző változathoz képest. Ez önmagában nem bizonyít tartós előnyt; nézd meg a mérési szóródást is. ") +
            "Minden lépést külön sorozatban, az előző változathoz viszonyítunk. A hatások függnek az átírások sorrendjétől, és nem adhatók össze a teljes gyorsulássá.";
    }
}
