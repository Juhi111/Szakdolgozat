using QuestPDF.Fluent;
using QuestPDF.Helpers;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
namespace SqlPlanVisualizer.Infrastructure.FileSystem;

public partial class PdfService
{
    /// <summary>Az átírás, eredményellenőrzés és mért idők rövid összegzését közös skálájú összehasonlítással rajzolja a PDF-be.</summary>
    private static void ComposeCompactComparison(ColumnDescriptor column, SqlRewriteComparison comparison)
    {
        SectionTitle(column, "Mit változtattunk?");
        column.Item().Text(comparison.Suggestion.Title).SemiBold();
        Field(column, "Alkalmazott átírások", comparison.Suggestion.AppliedChanges);
        Field(column, "Magyarázat", comparison.Suggestion.BriefExplanation);
        SectionTitle(column, "Mit mutatott az ellenőrzés?");
        column.Item().Text(comparison.EquivalenceStatus);
        Field(column, "Mérési értékelés", comparison.PerformanceAssessment);
        if (comparison.Execution is { } execution)
        {
            var benchmark = execution.Benchmark;
            double maximum = Math.Max(benchmark.OriginalMedian, benchmark.SuggestedMedian);
            foreach (var row in new[] { ("Eredeti", benchmark.OriginalMedian), ("Javasolt", benchmark.SuggestedMedian) })
            {
                column.Item().Text($"{row.Item1}: {row.Item2.ToString("N3", HungarianCulture)} ms");
                float width = maximum > 0 ? (float)(440 * row.Item2 / maximum) : 0;
                if (width > 0)
                    column.Item().Width(width).Height(12).Background(row.Item1 == "Eredeti" ? Colors.Blue.Lighten2 : Colors.Teal.Lighten2);
            }
            column.Item().Text($"Közös skála, mediánok; {benchmark.Samples.Count} mérési pár, bemelegítés nélkül. A mérés az adott adatpillanatra és környezetre vonatkozik.").FontSize(9);
        }
        else
            column.Item().Text(comparison.TimingSummary);
        if (comparison.StepMeasurements.Count > 0)
        {
            Field(column, "Melyik átírás segített?", comparison.StepImpactSummary);
            foreach (var step in comparison.RankedSteps)
                column.Item().Text($"{step.Title}: {step.Step.BeforeMedian:N3} → {step.Step.AfterMedian:N3} ms. {(step.Checked ? "A vizsgált sorok egyeztek." : "Eredményegyezés nem igazolt vagy üres eredmény.")}");
        }
        SectionTitle(column, "Javasolt SQL");
        column.Item().Background(Colors.Grey.Lighten4).Padding(10).Text(SavedSql(comparison.Suggestion.SuggestedSql)).FontSize(9);
        SectionTitle(column, "Mi maradt megvizsgálandó?");
        if (comparison.SqlFindings.Count == 0 && comparison.PlanFindings.Count == 0)
            column.Item().Text("A jelenlegi szabályok nem jeleztek további találatot. Ez nem bizonyítja, hogy a lekérdezés minden környezetben optimális.");
        foreach (var finding in comparison.SqlFindings)
            column.Item().Text(finding.Title + " — " + finding.NextStep);
        foreach (var finding in comparison.PlanFindings.GroupBy(f => f.RuleId).Select(g => g.First()))
            column.Item().Text(finding.Title + " — " + finding.NextStep);
    }
}
