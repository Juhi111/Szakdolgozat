using Microsoft.Win32;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using System.IO;
using System.Windows;

namespace SqlPlanVisualizer.Desktop.Services
{
    /// <summary>A PDF-export fájlválasztását és felületi visszajelzéseit kezeli.</summary>
    public class PdfExportService
    {
        private readonly PdfService pdfService = new();

        public Task ExportAnalysisSummaryToPdfAsync(CombinedAnalysisResult result, SqlRewriteComparison? comparison = null)
        {
            ArgumentNullException.ThrowIfNull(result);

            return ExportAsync((path, detailed) => pdfService.SaveResultToPdf(result, path, comparison, detailed));
        }

        public Task ExportComparisonToPdfAsync(SqlRewriteComparison comparison)
        {
            ArgumentNullException.ThrowIfNull(comparison);
            return ExportAnalysisSummaryToPdfAsync(comparison.Original, comparison);
        }

        public Task ExportHistoryToPdfAsync(AnalysisHistoryEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);

            return ExportAsync((path, detailed) => pdfService.SaveHistoryToPdf(entry, path, detailed));
        }

        private async Task ExportAsync(Action<string, bool> save)
        {
            try
            {
                var owner = Application.Current.Windows
                    .OfType<Window>()
                    .FirstOrDefault(window => window.IsActive)
                    ?? Application.Current.MainWindow;

                var dialog = new SaveFileDialog
                {
                    Title = "Elemzési összegzés mentése",
                    Filter = "Rövid elemzési riport (*.pdf)|*.pdf|Részletes technikai riport (*.pdf)|*.pdf",
                    FilterIndex = 1,
                    DefaultExt = ".pdf",
                    AddExtension = true,
                    OverwritePrompt = true,
                    FileName = "Elemzés.pdf"
                };

                if (dialog.ShowDialog(owner) != true)
                    return;

                string path = dialog.FileName;

                bool detailed = dialog.FilterIndex == 2;
                await Task.Run(() => save(path, detailed));

                MessageBox.Show(
                    "Az elemzési összegzés PDF-mentése elkészült.",
                    "PDF mentése",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (UnauthorizedAccessException)
            {
                MessageBox.Show(
                    "Nincs jogosultság a kiválasztott fájl írásához. Válassz másik mentési helyet.",
                    "PDF mentési hiba",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch (IOException ex)
            {
                MessageBox.Show(
                    $"Nem sikerült menteni a PDF-fájlt. Ellenőrizd a mentési helyet, és hogy a fájlt nem használja-e másik program.\n\n{ex.Message}",
                    "PDF mentési hiba",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                // A PDF-generálás hibája ne jusson az async void parancsig.
                MessageBox.Show(
                    $"Nem sikerült elkészíteni a PDF-dokumentumot.\n\n{ex.Message}",
                    "PDF mentési hiba",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }
    }
}
