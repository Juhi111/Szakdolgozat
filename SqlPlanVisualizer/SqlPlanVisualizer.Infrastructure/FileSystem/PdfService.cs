using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models.History;

namespace SqlPlanVisualizer.Infrastructure.FileSystem
{
    /// <summary>A párosított elemzés teljes, többoldalas PDF-összegzését készíti el.</summary>
    public partial class PdfService
    {
        private static readonly CultureInfo HungarianCulture = CultureInfo.GetCultureInfo("hu-HU");

        static PdfService()
        {
            QuestPDF.Settings.License = LicenseType.Community;
        }

        /// <summary>
        /// Először ideiglenes fájlba generál, és csak siker esetén cseréli a célfájlt.
        /// A mentési és dokumentumgenerálási hibákat a hívó kezeli.
        /// </summary>
        public void SaveHistoryToPdf(AnalysisHistoryEntry result, string path, bool includeTechnicalDetails = false)
        {
            ArgumentNullException.ThrowIfNull(result);
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            SaveDocument(CreateDocument(result, result.Comparison is null ? null : HistorySnapshot.Restore(result).Comparison, includeTechnicalDetails), path);
        }

        private static void SaveDocument(IDocument document, string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            string destination = Path.GetFullPath(path);
            string temporaryPath = Path.Combine(Path.GetDirectoryName(destination)!, $".sqlplan-{Guid.NewGuid():N}.tmp");

            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    document.GeneratePdf(stream);
                }

                File.Move(temporaryPath, destination, overwrite: true);
            }
            finally
            {
                // Egy takarítási hiba ne fedje el az eredeti mentési hibát.
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>A friss elemzés eredményét PDF-be menti.</summary>
        public void SaveResultToPdf(CombinedAnalysisResult result, string path, SqlRewriteComparison? comparison = null, bool includeTechnicalDetails = false)
        {
            ArgumentNullException.ThrowIfNull(result);

            var entry = new AnalysisHistoryMapper().Map(
                result,
                includeSourceFiles: false,
                sqlText: null,
                explainJson: null);

            if (comparison is not null && !ReferenceEquals(comparison.Original, result))
                throw new ArgumentException("Az összehasonlítás másik eredeti elemzéshez tartozik.", nameof(comparison));
            SaveDocument(CreateDocument(entry, comparison, includeTechnicalDetails), path);
        }

        private static IDocument CreateDocument(AnalysisHistoryEntry result, SqlRewriteComparison? comparison = null, bool includeTechnicalDetails = false)
        {
            return Document.Create(document => document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(style => style.FontSize(10).FontColor(Colors.Grey.Darken3));
                page.Header().PaddingBottom(12).Text("SqlPlanVisualizer").FontSize(10).FontColor(Colors.Grey.Darken1);
                page.Content().Column(column =>
                {
                    column.Spacing(10);
                    column.Item().Text("Elemzési összegzés").FontSize(24).SemiBold().FontColor(Colors.Blue.Darken3);
                    if (!string.IsNullOrWhiteSpace(result.Label)) column.Item().Text(result.Label).FontSize(12).SemiBold();
                    column.Item().Background(Colors.Grey.Lighten4).Padding(12).Column(info =>
                    {
                        info.Spacing(5);
                        info.Item()
    .Text(result.IsSqlOnly ? $"{result.StatementIndex}. SQL-utasítás – statikus elemzés, végrehajtási terv nélkül" : result.StatementIndex == 0 ? $"Önálló tervelemzés - {result.PlanIndex}. végrehajtási terv" : $"{result.StatementIndex}. SQL-utasítás - {result.PlanIndex}. végrehajtási terv").SemiBold();
                        if (result.PlanOrigin is { } origin)
                            info.Item().Text(origin.Description);
                        if (!result.IsSqlOnly)
                        {
                            info.Item().Text($"Tervezési idő: {FormatTime(result.PlanningTime)}");
                            info.Item().Text($"Végrehajtási idő: {FormatTime(result.ExecutionTime)}");
                        }
                    });

                    if (result.SqlText is { Length: > 0 } sql)
                    {
                        SectionTitle(column, "Mentett SQL");
                        column.Item().Background(Colors.Grey.Lighten4).Padding(10).Text(sql).FontSize(9);
                    }
                    else if (result.Comparison is not null || result.Plan is not null || result.IsSqlOnly)
                        column.Item().Text("Az SQL-forrás nem került az előzménybe. A mentett eredmények adatbázis-kapcsolat nélkül olvashatók.").FontSize(9);
                    SectionTitle(column, "Mit érdemes átnézned?");
                    column.Item().Text(AnalysisOverview.Describe(result));
                    foreach (var item in AnalysisOverview.Create(result))
                        Card(column, item.Title, body =>
                        {
                            Field(body, "Röviden", item.Brief);
                            Field(body, "Következő lépés", item.NextStep);
                            if (includeTechnicalDetails)
                                foreach (var evidence in item.Evidence)
                                {
                                    Field(body, evidence.Label, evidence.Description);
                                }
                            if (includeTechnicalDetails)
                                foreach (var recommendation in item.DetailRecommendations)
                                    Field(body, "Részletes javaslat és feltételek", recommendation);
                        });
                    if (includeTechnicalDetails)
                    {
                        ComposeIndexAssessment(column, result.IndexAssessment);
                        ComposeMetadataEvidence(column, result.IndexAssessment);
                        if (comparison is null && result.Plan is not null)
                            PlanOutline(column, "Mentett terv műveletei", HistorySnapshot.Restore(result).Analysis.Pair.Plan.Root);
                    }
                    else
                        column.Item().Text("Rövid riport. A teljes megfigyelések és adatbázisadatok a részletes technikai exportban érhetők el.").FontSize(9);
                    if (comparison is not null)
                    {
                        column.Item().PageBreak();
                        if (includeTechnicalDetails)
                            ComposeComparison(column, comparison);
                        else
                            ComposeCompactComparison(column, comparison);
                    }
                });
                page.Footer().PaddingTop(12).AlignRight().Text(text =>
                {
                    text.CurrentPageNumber();
                    text.Span(" / ");
                    text.TotalPages();
                });
            }));
        }

        private static string FormatTime(double? value)
        {
            return value is double time && double.IsFinite(time) && time >= 0
                ? $"{time.ToString("N2", HungarianCulture)} ms"
                : "Nincs adat";
        }

        private static void SectionTitle(ColumnDescriptor column, string title)
        {
            column.Item().PaddingTop(8).EnsureSpace(140).Text(title).FontSize(15).SemiBold().FontColor(Colors.Blue.Darken3);
        }

        private static void Card(ColumnDescriptor column, string title, Action<ColumnDescriptor> content)
        {
            // A hosszú találat több oldalra törhet; nincs ShowEntire korlátozás.
            column.Item().EnsureSpace(100).Border(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(12).Column(body =>
            {
                body.Spacing(6);
                body.Item().Text(title).FontSize(12).SemiBold();
                content(body);
            });
        }

        private static void Field(ColumnDescriptor column, string label, string? value)
        {
            column.Item().Text(text =>
            {
                text.Span(label + ": ").SemiBold();
                text.Span(string.IsNullOrWhiteSpace(value) ? "Nincs adat" : value);
            });
        }
    }
}
