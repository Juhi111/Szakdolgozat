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
using System.Windows.Controls;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Core.Models.History;
using Microsoft.Win32;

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
            var explain = new PostgreSqlExplainService();
            var comparison = new SqlRewriteComparisonService(explain, dependencies.SqlAnalysis, AnalysisServiceFactory.CreatePlanAnalysisService(settings),
                new PostgreSqlMetadataService(), new PostgreSqlIndexMetadataService(), new PostgreSqlRewriteExecutionService());
            var measurement = new QuickOptimizationMeasurementService(dependencies.Workflow, explain, comparison);
            _viewModel = new QuickOptimizationViewModel(new FileDialogService(), new TextFileReader(), _databaseSession, dependencies.Workflow, rewriteService, measurement);

            DataContext = _viewModel;
            _viewModel.ConfigureHistory(ExportHistoryAsync, ConfirmHistoryDeleteAsync);
            _viewModel.NavigationRequested += target => ScreenTabs.SelectedItem = target switch { "plans" => PlansTab, "diagnostics" => DiagnosticsTab, _ => KnowledgeTab };
            Closing += (_, e) => { if (!EmbeddedPractice.ConfirmClose()) e.Cancel = true; };
            Closed += (_, _) =>
            {
                if (DataContext is not QuickOptimizationViewModel vm) return;
                vm.CancelMeasurement();
                vm.CancelRoutineUpdate();
                vm.RoutineBrowser.Cancel();
                vm.RoutineBatch.Cancel();
                vm.CancelPlan();
                vm.Offline.Cancel();
            };
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
        {
            MessageBox.Show($"Nem sikerült betölteni a konfigurációt:\n{ex.Message}", "Konfigurációs hiba", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
            throw;
        }
    }

    private void OpenRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string rule } && DataContext is QuickOptimizationViewModel vm)
        {
            vm.Knowledge.OpenRule(rule);
            ScreenTabs.SelectedItem = KnowledgeTab;
        }
    }

    private void ShowComparison_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: QuickOptimizationSuggestionViewModel { Comparison: { } comparison } } && DataContext is QuickOptimizationViewModel vm)
        {
            vm.ViewComparison(comparison);
            ScreenTabs.SelectedItem = PlansTab;
        }
    }

    private void Practice_ArticleRequested(object? sender, KnowledgeArticleEventArgs e)
    {
        if (DataContext is QuickOptimizationViewModel vm) vm.Knowledge.OpenArticle(e.ArticleId);
        ScreenTabs.SelectedItem = KnowledgeTab;
        e.Handled = true;
    }

    private async void History_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is QuickOptimizationViewModel vm) await vm.History.LoadAsync();
    }

    private async void History_SettingsRequested(object? sender, EventArgs e)
    {
        new SettingsWindow { Owner = this }.ShowDialog();
        if (DataContext is QuickOptimizationViewModel vm) await vm.History.ReloadSettingsAsync();
    }

    private async Task ExportHistoryAsync(AnalysisHistoryEntry entry)
    {
        var dialog = new SaveFileDialog { Title = "Elemzés exportálása PDF-be", Filter = "PDF (*.pdf)|*.pdf", FileName = $"sql-elemzes-{entry.CreatedAt:yyyyMMdd-HHmmss}.pdf", DefaultExt = ".pdf", AddExtension = true };
        if (dialog.ShowDialog(this) == true) await Task.Run(() => new PdfService().SaveHistoryToPdf(entry, dialog.FileName));
    }

    private Task<bool> ConfirmHistoryDeleteAsync(HistoryDeleteRequest request)
    {
        string selection = request.Entries.Count == 1 ? $"{request.Entries[0].Entry.Label ?? "Elemzés"} ({request.Entries[0].Entry.CreatedAt.ToLocalTime():yyyy.MM.dd. HH:mm:ss})" : $"{request.Entries.Count} előzmény";
        string text = $"Törlöd a kijelölt előzményeket?\n\n{selection}\nMappa: {request.Directory}\n\nA törlés végleges; a később létrejött előzmények megmaradnak.";
        return Task.FromResult(MessageBox.Show(this, text, "Előzmények törlése", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);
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
