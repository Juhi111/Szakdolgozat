using QuestPDF.Fluent;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.FileSystem;

public partial class PdfService
{
    /// <summary>A mentett indexértékelést és adatforrását jeleníti meg, új katalóguslekérés nélkül.</summary>
    private static void ComposeIndexAssessment(ColumnDescriptor column, IndexAssessmentSnapshot? snapshot)
    {
        SectionTitle(column, "Adatbázis alapján pontosított javaslatok – eredeti terv");
        if (snapshot is null)
        {
            column.Item().Text(IndexAssessmentSnapshot.NotChecked);
            return;
        }
        column.Item().Text(snapshot.SourceText);
        column.Item().Text(snapshot.Guidance);
        foreach (var notice in snapshot.Notices)
            column.Item().Text(notice);
        if (snapshot.Items.Count == 0)
            column.Item().Text("Nem keletkezett indexillesztési megállapítás. Ez nem jelenti, hogy nincs megfelelő index.");
        foreach (var item in snapshot.Items)
            Card(column, item.Table + " – " + item.Title, body => Field(body, "Értékelés és javaslat", item.Description));
    }
    /// <summary>A részletes mellékletbe teszi az indexértékeléshez rögzített katalógusbizonyítékokat.</summary>
    private static void ComposeMetadataEvidence(ColumnDescriptor column, IndexAssessmentSnapshot? snapshot)
    {
        if (snapshot is not null && snapshot.Evidence.Count > 0)
        {
            column.Item().PageBreak();
            column.Item().PaddingTop(8).Text("Felhasznált adatbázisadatok – részletes melléklet").SemiBold();
            column.Item().Table(table =>
            {
                table.ColumnsDefinition(columns => { columns.RelativeColumn(); columns.RelativeColumn(3); });
                table.Header(header =>
                {
                    header.Cell().Padding(5).Text("Tábla / beállítás").SemiBold();
                    header.Cell().Padding(5).Text("Adatok és magyarázat").SemiBold();
                });
                foreach (var evidence in snapshot.Evidence)
                {
                    int separator = evidence.IndexOf(": ", StringComparison.Ordinal);
                    table.Cell().Padding(5).Text(separator < 0 ? "Egyéb adat" : evidence[..separator]).FontSize(8);
                    table.Cell().Padding(5).Text(separator < 0 ? evidence : evidence[(separator + 2)..]).FontSize(8);
                }
            });
        }
    }
}
