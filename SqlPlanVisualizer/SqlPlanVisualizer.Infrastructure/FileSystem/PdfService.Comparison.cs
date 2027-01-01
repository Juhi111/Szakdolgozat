using SqlPlanVisualizer.Infrastructure.PostgreSql;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.FileSystem;

public partial class PdfService
{
    /// <summary>A részletes exporthoz a forrásokat, ellenőrzéseket, mérési köröket és tervmegfigyeléseket írja ki.</summary>
    private static void ComposeComparison(ColumnDescriptor column, SqlRewriteComparison result)
    {
        column.Item().Text("SQL-javaslat és tervösszehasonlítás").FontSize(22).SemiBold().FontColor(Colors.Blue.Darken3);
        column.Item().Text(result.Suggestion.Title).FontSize(14).SemiBold();
        column.Item().Background(Colors.Amber.Lighten4).Padding(10).Text(result.EquivalenceStatus);
        Field(column, "Mérési következtetés", result.PerformanceAssessment);
        Field(column, "Értékelés", result.TimingAssessment);
        if (result.Suggestion.HasRemainingAnalysis)
            Field(column, "A javaslat formai elemzése", result.Suggestion.RemainingFindingsText);
        if (result.Suggestion.AppliedSteps.Count > 0)
            Field(column, "Elvégzett módosítások", result.Suggestion.AppliedChanges);
        Field(column, "Mi változott?", result.Suggestion.BriefExplanation);
        if (result.Suggestion.HasDetailedExplanation)
            Field(column, "Az átírás részletes magyarázata", result.Suggestion.Explanation);
        Field(column, "Alkalmazási feltételek", result.Suggestion.Preconditions);
        Field(column, "Metaadat-ellenőrzés a tervlekéréskor", result.MetadataCheck.Description);
        SectionTitle(column, "Eredeti SQL");
        column.Item().Background(Colors.Grey.Lighten4).Padding(10).Text(SavedSql(result.Suggestion.OriginalSql)).FontSize(9);
        SectionTitle(column, "Javasolt SQL");
        column.Item().Background(Colors.Grey.Lighten4).Padding(10).Text(SavedSql(result.Suggestion.SuggestedSql)).FontSize(9);
        Field(column, "Eredeti terv eredete", result.ComparisonOriginalPlan.Origin?.Description);
        Field(column, "Javasolt terv eredete", result.SuggestedPlan.Origin?.Description);
        SectionTitle(column, "Eredeti és javasolt terv adatai");
        var before = result.ComparisonOriginalPlan;
        var after = result.SuggestedPlan;
        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns => { columns.RelativeColumn(2); columns.RelativeColumn(); columns.RelativeColumn(); });
            table.Header(header =>
            {
                foreach (string title in new[] { "Adat", "Eredeti", "Javasolt" })
                    header.Cell().Background(Colors.Blue.Lighten4).Padding(6).Text(title).SemiBold();
            });
            void Row(string name, string original, string suggested)
            {
                foreach (string text in new[] { name, original, suggested })
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(6).Text(text);
            }
            Row("Terv módja", CaptureMode(before.Origin?.Mode), CaptureMode(after.Origin?.Mode));
            Row("Tervezési idő", FormatTime(before.PlanningTime), FormatTime(after.PlanningTime));
            if (result.Execution is { } execution)
            {
                var benchmark = execution.Benchmark;
                Row("Végrehajtási idő – medián", FormatTime(benchmark.OriginalMedian), FormatTime(benchmark.SuggestedMedian));
                Row("Minimum", FormatTime(benchmark.Samples.Min(s => s.OriginalMilliseconds)), FormatTime(benchmark.Samples.Min(s => s.SuggestedMilliseconds)));
                Row("Maximum", FormatTime(benchmark.Samples.Max(s => s.OriginalMilliseconds)), FormatTime(benchmark.Samples.Max(s => s.SuggestedMilliseconds)));
                Row("Mérési körök", benchmark.Samples.Count.ToString(), benchmark.Samples.Count.ToString());
            }
            else
                Row("Végrehajtási idő", FormatTime(before.ExecutionTime), FormatTime(after.ExecutionTime));
            Row("Gyökér becsült teljes költsége", Metric(before.Root.TotalCost), Metric(after.Root.TotalCost));
            Row("Gyökér tényleges sorai / végrehajtás", Metric(before.Root.ActualRows), Metric(after.Root.ActualRows));
            Row("SQL-találatok száma", result.Original.SqlFindings.Count.ToString(), result.SqlFindings.Count.ToString());
            Row("Tervtalálatok száma", result.ComparisonOriginalFindings.Count.ToString(), result.PlanFindings.Count.ToString());
        });
        column.Item().Text(result.Execution is null
            ? "A költség nem időérték. A mérések eltérő időpontban készültek; az adatok, terhelés és gyorsítótár változhattak."
            : "A költség nem időérték. A mérési sorozat közös adatpillanatot használ; a terhelés és a gyorsítótár futtatásonként változhat.").FontSize(9);
        if (result.Execution is { } report)
        {
            SectionTitle(column, "Mérési minták (a bemelegítés nélkül)");
            foreach (var sample in report.Benchmark.Samples)
                column.Item().Text($"{sample.Round}. kör – {(sample.OriginalFirst ? "eredeti → javasolt" : "javasolt → eredeti")}: {sample.OriginalMilliseconds:N3} ms / {sample.SuggestedMilliseconds:N3} ms");
            column.Item().Text("A következő fák a mediánhoz legközelebbi ténylegesen mért terveket mutatják.").FontSize(9);
        }
        if (result.StepMeasurements.Count > 0)
        {
            SectionTitle(column, "Módosítások külön mérése");
            column.Item().Text("Minden lépést az előző változathoz hasonlítottunk, külön mérési sorozatban. A hatás függ a korábbi módosításoktól; nem az összes lehetséges kombinációt vizsgáltuk.");
            foreach (var step in result.StepMeasurements)
            {
                SectionTitle(column, $"{step.Index}. {step.Title}");
                Field(column, "Értékelés", step.Assessment);
                Field(column, "Eredményellenőrzés", step.ResultStatus);
                Field(column, "Mérési adatok", step.Execution.Benchmark.Summary);
                foreach (var sample in step.Execution.Benchmark.Samples)
                    column.Item().Text($"{sample.Round}. kör: előtte {sample.OriginalMilliseconds:N3} ms, utána {sample.SuggestedMilliseconds:N3} ms; {(sample.OriginalFirst ? "előző változat" : "módosított változat")} futott előbb.");
                column.Item().Background(Colors.Grey.Lighten4).Padding(8).Text(SavedSql(step.AfterSql)).FontSize(9);
            }
        }
        PlanOutline(column, "Eredeti terv műveletei", before.Root);
        PlanOutline(column, "Javasolt terv műveletei", after.Root);
        if (result.SqlFindings.Count == 0)
        {
            SectionTitle(column, "Javasolt SQL találatai (0)");
            column.Item().Text("A javasolt SQL-re nem keletkezett találat.");
        }
        foreach (var finding in result.SqlFindings)
            Card(column, $"Javasolt SQL találata: {finding.Title}", body => { Field(body, "Röviden", finding.Brief); Field(body, "Következő lépés", finding.NextStep); Field(body, "Részletek", finding.Description); Field(body, "Javaslat", finding.Recommendation); });
        if (result.PlanFindings.Count == 0)
        {
            SectionTitle(column, "Javasolt terv találatai (0)");
            column.Item().Text("A javasolt tervre nem keletkezett találat.");
        }
        foreach (var finding in result.PlanFindings)
            Card(column, $"Javasolt terv találata: {finding.Title}", body =>
            {
                Field(body, "Művelet", finding.Node.NodeType + " " + finding.Node.RelationName);
                Field(body, "Röviden", finding.Brief);
                Field(body, "Következő lépés", finding.NextStep);
                Field(body, "Részletek", finding.Description);
                Field(body, "Javaslat", finding.Recommendation);
            });
    }

    /// <summary>A tervfát iteratívan járja be, számozott útvonalakkal, hogy a PDF-ben is követhető legyen a hierarchia.</summary>
    private static void PlanOutline(ColumnDescriptor column, string title, PlanNode root)
    {
        SectionTitle(column, title);
        var stack = new Stack<(PlanNode Node, string Path)>();
        stack.Push((root, "1"));
        while (stack.Count > 0)
        {
            var (node, path) = stack.Pop();
            column.Item().Text($"{path}: {node.NodeType} {node.RelationName}");
            for (int i = node.Children.Count - 1; i >= 0; i--)
                stack.Push((node.Children[i], $"{path}.{i + 1}"));
        }
    }
    private static string SavedSql(string? sql) => string.IsNullOrWhiteSpace(sql) ? "A forrás mentése ki volt kapcsolva; az SQL nem része ennek az előzménynek." : SqlDisplayFormatter.Format(sql);
    private static string Metric(double? value) => value is double number && double.IsFinite(number) ? number.ToString("N3", HungarianCulture) : "Nincs adat";
    private static string CaptureMode(PlanCaptureMode? mode) => mode switch { PlanCaptureMode.Actual => "Mért", PlanCaptureMode.Estimated => "Becsült", _ => "Ismeretlen" };
}
