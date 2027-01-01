using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Visualization;

/// <summary>Egy összehasonlítás egyszer kiszámított, közösen megjelenített kártyái.</summary>
public sealed class PlanComparisonPresentation
{
    /// <summary>Legfeljebb öt fontos műveletcsoportot emel ki; a többi kártyát is megőrzi a részletes nézethez.</summary>
    public PlanComparisonPresentation(SqlRewriteComparison comparison)
    {
        var cards = PlanChangeCard.Create(comparison.ComparisonOriginalPlan.Root, comparison.SuggestedPlan.Root);
        double maximumWork = cards.Select(card => card.WorkWeight).DefaultIfEmpty(0).Max();
        var findingKeys = comparison.ComparisonOriginalFindings.Concat(comparison.PlanFindings)
            .Select(finding => PlanStructureComparison.Key(finding.Node)).ToHashSet(StringComparer.Ordinal);
        HighlightedPlanChanges = cards.Where(card => card.IsStructuralChange ||
                maximumWork > 0 && card.WorkWeight >= maximumWork * 0.05 || findingKeys.Contains(card.Key))
            .OrderByDescending(card => card.IsStructuralChange).ThenByDescending(card => card.WorkWeight).Take(5).ToArray();
        var highlightedKeys = HighlightedPlanChanges.Select(card => card.Key).ToHashSet(StringComparer.Ordinal);
        AdditionalPlanChanges = cards.Where(card => !highlightedKeys.Contains(card.Key)).ToArray();
        ChangeStories = PlanChangeStory.Create(comparison.ComparisonOriginalPlan.Root, comparison.SuggestedPlan.Root);
    }

    public IReadOnlyList<PlanChangeCard> HighlightedPlanChanges { get; }
    public IReadOnlyList<PlanChangeCard> AdditionalPlanChanges { get; }
    public IReadOnlyList<PlanChangeStory> ChangeStories { get; }
    public string AdditionalChangesHeader => $"További műveletek ({AdditionalPlanChanges.Count}) — minden adat megtekintése";
    public string ChangeStoriesSummary => ChangeStories.Count == 0 ? "A két terv ugyanazokat a műveleteket használja."
        : $"{ChangeStories.Count} változás: így dolgozik másként a javasolt lekérdezés.";
}
