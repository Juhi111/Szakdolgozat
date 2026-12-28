using SqlPlanVisualizer.Core.Models;
namespace SqlPlanVisualizer.Core.Visualization;

/// <summary>Korábbi előzményekben tárolt lépésmérések PDF-értékelése.</summary>
public sealed record RewriteImpact(RewriteStepMeasurement Step, double SavedMilliseconds, bool Checked)
{
    public string Title => $"{Step.Index}. {Step.Title}";
    public static IReadOnlyList<RewriteImpact> Create(IEnumerable<RewriteStepMeasurement> steps)
    {
        var impacts = steps.Select(step => new RewriteImpact(step, step.BeforeMedian - step.AfterMedian,
            step.Execution.ResultCheck.Status == ResultCheckStatus.MatchingRows && !step.Execution.ResultCheck.BothEmpty)).OrderByDescending(i => i.SavedMilliseconds).ToArray();
        return impacts;
    }
    public static string Summary(IEnumerable<RewriteStepMeasurement> steps)
    {
        var impacts = Create(steps);
        if (impacts.Count == 0)
            return "Ez az előzmény nem tartalmaz módosításonkénti mérést.";
        var best = impacts.FirstOrDefault(i => i.Checked && i.SavedMilliseconds > 0);
        return (best is null ? "Nincs ellenőrzött, nem üres eredményű lépés, amely mért időcsökkenést mutatott. " :
            $"A legnagyobb mért mediáncsökkenés: {best.Title} – {best.SavedMilliseconds:N3} ms az előző változathoz képest. Ez önmagában nem bizonyít tartós előnyt; nézd meg a mérési szóródást is. ") +
            "Minden lépést külön sorozatban, az előző változathoz viszonyítunk. A hatások függnek az átírások sorrendjétől, és nem adhatók össze a teljes gyorsulássá.";
    }
}
