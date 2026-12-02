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
        private AnalysisSummaryViewModel? _lastViewModel;
        private AnalysisSummaryWindow? _lastWindow;
        public bool ConfirmFilePair(int statementIndex, int planIndex) => MessageBox.Show(
            $"A kiválasztott {statementIndex}. SQL-utasításhoz tartozik a(z) {planIndex}. betöltött terv? A fájlokból ezt nem tudjuk igazolni.",
            "SQL és terv párosítása", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        public void Show(CombinedAnalysisResult result, string? analyzedSql = null, DatabaseSession? session = null, SqlRewriteComparisonService? comparisonService = null, SqlPlanVisualizer.Core.Analysis.SqlAnalysisService? sqlAnalysis = null)
        {
            ArgumentNullException.ThrowIfNull(result);

            if (_lastWindow is not null && ReferenceEquals(_lastViewModel?.Result, result))
            {
                _lastWindow.Activate();
                return;
            }
            var viewModel = ReferenceEquals(_lastViewModel?.Result, result) ? _lastViewModel! : new AnalysisSummaryViewModel(result, analyzedSql, session, comparisonService, sqlAnalysis);
            _lastViewModel = viewModel;
            var window = new AnalysisSummaryWindow(viewModel)
            {
                Owner = Application.Current.MainWindow
            };

            _lastWindow = window;
            window.Closed += (_, _) => { if (ReferenceEquals(_lastWindow, window)) _lastWindow = null; };
            window.Show();
        }
    }
}
