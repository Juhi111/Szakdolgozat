using System.Windows;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Desktop.Views;

namespace SqlPlanVisualizer.Desktop.Services
{
    /// <summary>
    /// Külön ablakban megjeleníti az elkészült elemzési összegzést.
    /// </summary>
    public class AnalysisSummaryWindowService : IAnalysisSummaryWindowService
    {
        public bool ConfirmFilePair(int statementIndex, int planIndex) => MessageBox.Show(
            $"A kiválasztott {statementIndex}. SQL-utasításhoz tartozik a(z) {planIndex}. betöltött terv? A fájlokból ezt nem tudjuk igazolni.",
            "SQL és terv párosítása", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        public void Show(CombinedAnalysisResult result, string? analyzedSql = null, DatabaseSession? session = null, SqlRewriteComparisonService? comparisonService = null, SqlPlanVisualizer.Core.Analysis.SqlAnalysisService? sqlAnalysis = null)
        {
            ArgumentNullException.ThrowIfNull(result);

            var viewModel = new AnalysisSummaryViewModel(result, analyzedSql, session, comparisonService, sqlAnalysis);
            var window = new AnalysisSummaryWindow(viewModel)
            {
                Owner = Application.Current.MainWindow
            };

            window.Show();
        }
    }
}