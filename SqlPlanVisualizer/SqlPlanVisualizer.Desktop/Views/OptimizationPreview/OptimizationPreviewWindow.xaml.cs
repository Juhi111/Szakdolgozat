using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace SqlPlanVisualizer.Desktop.Views.OptimizationPreview;

public partial class OptimizationPreviewWindow : Window
{
    private readonly DatabaseSession _databaseSession = new();
    private readonly DatabaseConnectionProfileService _connectionProfiles = new();
    private readonly QuickOptimizationViewModel _viewModel;

    public OptimizationPreviewWindow()
    {
        InitializeComponent();

        try
        {
            var settings = AppSettingsLoader.Load();
            var dependencies = MainViewModelDependencies.Create(settings);

            var rewriteService = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault());
            _viewModel = new QuickOptimizationViewModel(new FileDialogService(), new TextFileReader(), _databaseSession, dependencies.Workflow, rewriteService);

            DataContext = _viewModel;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
        {
            MessageBox.Show($"Nem sikerült betölteni a konfigurációt:\n{ex.Message}", "Konfigurációs hiba", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
            throw;
        }
    }

    private void ConfigureConnection_Click(object sender, RoutedEventArgs e)
    {
        var connectionViewModel = new DatabaseConnectionViewModel(
            new PostgreSqlConnectionService(),
            _databaseSession,
            _connectionProfiles);

        var window = new DatabaseConnectionWindow(connectionViewModel)
        {
            Owner = this
        };

        window.ShowDialog();

        _viewModel.RefreshConnectionStatus();
    }
}
