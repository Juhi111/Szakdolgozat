using System.Windows;
using SqlPlanVisualizer.Desktop.ViewModels;

namespace SqlPlanVisualizer.Desktop.Views
{
    public partial class AnalysisSummaryWindow : Window
    {
        private PlanVisualizationWindow? _visualizationWindow;
        private SqlRewriteWindow? _rewriteWindow;
        private IndexMetadataWindow? _indexWindow;

        public AnalysisSummaryWindow(AnalysisSummaryViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);

            InitializeComponent();
            DataContext = viewModel;
            Closed += (_, _) => viewModel.RewriteComparison?.Cancel();
        }

        private void OpenVisualization_Click(object sender, RoutedEventArgs e)
        {
            if (_visualizationWindow is not null) { _visualizationWindow.Activate(); return; }
            var viewModel = (AnalysisSummaryViewModel)DataContext;
            _visualizationWindow = new PlanVisualizationWindow(viewModel.Result, viewModel.AnalyzedStatementSql) { Owner = this };
            _visualizationWindow.Closed += (_, _) => _visualizationWindow = null;
            _visualizationWindow.Show();
        }

        private void OpenRewrites_Click(object sender, RoutedEventArgs e)
        {
            if (_rewriteWindow is not null) { _rewriteWindow.Activate(); return; }
            _rewriteWindow = new SqlRewriteWindow((AnalysisSummaryViewModel)DataContext) { Owner = this };
            _rewriteWindow.Closed += (_, _) => _rewriteWindow = null;
            _rewriteWindow.Show();
        }

        private void OpenIndexes_Click(object sender, RoutedEventArgs e)
        {
            if (_indexWindow is not null) { _indexWindow.Activate(); return; }
            _indexWindow = new IndexMetadataWindow(((AnalysisSummaryViewModel)DataContext).IndexMetadata) { Owner = this };
            _indexWindow.Closed += (_, _) => _indexWindow = null;
            _indexWindow.Show();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}