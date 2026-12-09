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
using System.Windows.Threading;
using SqlPlanVisualizer.Desktop.Controls;
using SqlPlanVisualizer.Core.Models.History;
using Microsoft.Win32;

namespace SqlPlanVisualizer.Desktop.Views.OptimizationPreview;

public partial class OptimizationPreviewWindow : Window
{
    private readonly DatabaseSession _databaseSession = new();
    private readonly DatabaseConnectionProfileService _connectionProfiles = new();
    private readonly QuickOptimizationViewModel _viewModel;
    private QuickOptimizationViewModel? _navigationViewModel;

    public OptimizationPreviewWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (_navigationViewModel is not null) _navigationViewModel.NavigationRequested -= NavigateTo;
            _navigationViewModel = e.NewValue as QuickOptimizationViewModel;
            if (_navigationViewModel is not null) _navigationViewModel.NavigationRequested += NavigateTo;
        };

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
            Closing += (_, e) => { if (!EmbeddedPractice.ConfirmClose()) e.Cancel = true; };
            Closed += (_, _) =>
            {
                if (_navigationViewModel is not null) _navigationViewModel.NavigationRequested -= NavigateTo;
                if (DataContext is not QuickOptimizationViewModel vm) return;
                vm.CancelAll();
            };
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
        {
            MessageBox.Show($"Nem sikerült betölteni a konfigurációt:\n{ex.Message}", "Konfigurációs hiba", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
            throw;
        }
    }

    private void NavigateTo(string target)
    {
        ScreenTabs.SelectedItem = target switch
        {
            "results" => ResultsTab, "suggestions" => SuggestedSqlTab, "details" => DetailsTab, "plans" => PlansTab,
            "diagnostics" => DiagnosticsTab, "knowledge" => KnowledgeTab, "practice" => PracticeTab,
            "batch" => RoutineBatchTab, "offline" => OfflineTab, "history" => HistoryTab, _ => QuickTab
        };
        if (target == "routine" && DataContext is QuickOptimizationViewModel vm) vm.InputSourceTabIndex = 2;
    }

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string target }) NavigateTo(target);
    }

    private void ShowSuggestedSql_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: QuickOptimizationSuggestionViewModel card }) return;
        NavigateTo("suggestions");
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (ScreenTabs.SelectedItem != SuggestedSqlTab || !SuggestedSqlList.Items.Contains(card)) return;
            SuggestedSqlList.UpdateLayout();
            if (SuggestedSqlList.ItemContainerGenerator.ContainerFromItem(card) is not ContentPresenter presenter) return;
            presenter.ApplyTemplate();
            if (presenter.ContentTemplate.FindName("SuggestedSqlCard", presenter) is not FrameworkElement target) return;
            target.Focus();
            double top = target.TransformToAncestor(SuggestedSqlScroll).Transform(new Point()).Y;
            SuggestedSqlScroll.ScrollToVerticalOffset(SuggestedSqlScroll.VerticalOffset + top);
        }));
    }

    private void ExitMenu_Click(object sender, RoutedEventArgs e) => Close();
    private void SettingsMenu_Click(object sender, RoutedEventArgs e) => History_SettingsRequested(sender, e);

    private void ShowConnectionMenu_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is QuickOptimizationViewModel vm)
            MessageBox.Show(this, vm.ConnectionSummary, "Kiválasztott kapcsolat", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ForgetConnectionMenu_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is QuickOptimizationViewModel { RoutineBatch.IsApplying: true }) return;
        _databaseSession.Clear();
        if (DataContext is QuickOptimizationViewModel vm) vm.RefreshConnectionStatus();
    }

    private void OpenRule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string rule } && DataContext is QuickOptimizationViewModel vm)
        {
            vm.Knowledge.OpenRule(rule);
            ScreenTabs.SelectedItem = KnowledgeTab;
        }
    }

    private void OpenArticle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string article } && DataContext is QuickOptimizationViewModel vm && vm.Knowledge.OpenArticle(article))
            ScreenTabs.SelectedItem = KnowledgeTab;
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

    private void RoutineTestConnection_Click(object? sender, EventArgs e)
    {
        if (DataContext is not QuickOptimizationViewModel vm || vm.RoutineBatch.IsBusy) return;
        var connection = new DatabaseConnectionViewModel(new PostgreSqlConnectionService(), vm.RoutineBatch.TestSession, _connectionProfiles);
        new DatabaseConnectionWindow(connection) { Owner = this, Title = "Rutinok elkülönített tesztadatbázisa" }.ShowDialog();
        vm.RoutineBatch.RefreshConnection();
    }

    private void ConfigureConnection_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is QuickOptimizationViewModel { RoutineBatch.IsApplying: true }) return;
        var connectionViewModel = new DatabaseConnectionViewModel(
            new PostgreSqlConnectionService(),
            _databaseSession,
            _connectionProfiles);

        var window = new DatabaseConnectionWindow(connectionViewModel)
        {
            Owner = this
        };

        window.ShowDialog();

        if (DataContext is QuickOptimizationViewModel vm) vm.RefreshConnectionStatus();
    }
}
