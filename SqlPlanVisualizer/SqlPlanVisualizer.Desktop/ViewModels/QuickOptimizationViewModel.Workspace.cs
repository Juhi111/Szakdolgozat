using System.Windows.Input;
using SqlPlanVisualizer.Desktop.Commands;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private CancellationTokenSource? _quickWorkflowCancellation;
    private int _workspaceRevision, _sqlFileLoad, _navigationRevision, _lastAnalyzedVersion = -1;
    public bool IsRunningWorkflow => _quickWorkflowCancellation is not null;
    private bool WorkflowCanRun => IsRunningWorkflow && !_quickWorkflowCancellation!.IsCancellationRequested && !IsMeasuring && !_isAnalyzing && _routineUpdateCancellation is null && _planCancellation is null && _databaseSession.HasConfiguration;
    public bool CanClearWorkspace => _routineUpdateCancellation is null;
    public ICommand OptimizeAndMeasureCommand { get; private set; } = null!;
    public ICommand OptimizeSelectedRoutineCommand { get; private set; } = null!;
    public ICommand ClearWorkspaceCommand { get; private set; } = null!;
    public ICommand CancelAllCommand { get; private set; } = null!;

    private void InitializeWorkspaceCommands()
    {
        OptimizeAndMeasureCommand = new AsyncRelayCommand(OptimizeAndMeasureAsync);
        OptimizeSelectedRoutineCommand = new AsyncRelayCommand(() => OptimizeAndMeasureCoreAsync(true));
        ClearWorkspaceCommand = new AsyncRelayCommand(() => { ClearWorkspace(); return Task.CompletedTask; });
        CancelAllCommand = new AsyncRelayCommand(() => { CancelAll(); return Task.CompletedTask; });
    }

    private void ResetForNewSql()
    {
        InvalidateRoutineContext();
        _sqlVersion++;
        _lastAnalyzedVersion = -1;
        CancelMeasurement(); CancelPlan();
        RoutineBatch.Cancel();
        _cancelOffline?.Invoke();
        _analysisSource = "live";
        Plans.Clear(); Diagnostics.Clear();
        _currentAnalysis = _currentSuggested = null;
        _currentComparison = null; _currentSql = _currentLabel = null;
        _currentIsSqlOnly = false;
        RewriteSuggestions = [];
    }

    public void CancelAll()
    {
        _quickWorkflowCancellation?.Cancel();
        _sqlVersion++;
        CancelMeasurement(); CancelPlan(); CancelRoutineUpdate();
        RoutineBrowser.Cancel(); RoutineBatch.Cancel(); Offline.Cancel();
        StatusMessage = "A folyamat megszakítása…";
    }

    public void ClearWorkspace()
    {
        if (!CanClearWorkspace) return;
        _workspaceRevision++; _sqlFileLoad++;
        CancelAll();
        _analysisSource = "live";
        InvalidateRoutineContext();
        SqlText = "";
        RewriteSuggestions = [];
        RoutineBrowser.Reset(); RoutineBatch.Reset(); Offline.Reset();
        Plans.Clear(); Diagnostics.Clear();
        _currentAnalysis = _currentSuggested = null; _currentComparison = null; _currentSql = _currentLabel = null;
        _currentIsSqlOnly = false; _lastAnalyzedVersion = -1;
        InputSourceTabIndex = SelectedTabIndex = 0;
        ResetNavigationHistory();
        StatusMessage = "Az elemzési felület üres. A kiválasztott kapcsolat és a mentett előzmények megmaradtak.";
        RefreshAvailability();
    }

    public Task OptimizeAndMeasureAsync() => OptimizeAndMeasureCoreAsync(false);

    private async Task OptimizeAndMeasureCoreAsync(bool selectedRoutine)
    {
        RefreshConnectionStatus();
        if (!CanStartAnalysis) return;
        if (selectedRoutine != (InputSourceTabIndex == 2))
        {
            StatusMessage = "A kiválasztott rutin vizsgálatához használd a Kiválasztott rutin optimalizálása gombot.";
            return;
        }
        if (!_databaseSession.HasConfiguration || _measurementService is null)
        {
            StatusMessage = "Az optimalizáláshoz és méréshez előbb válassz adatbázis-kapcsolatot.";
            return;
        }
        using var cancellation = new CancellationTokenSource();
        _quickWorkflowCancellation = cancellation;
        int workspace = _workspaceRevision;
        int navigation = _navigationRevision;
        long connection = _databaseSession.Version;
        RefreshAvailability();
        try
        {
            await AnalyzeSqlCoreAsync(true);
            cancellation.Token.ThrowIfCancellationRequested();
            if (workspace != _workspaceRevision || connection != _databaseSession.Version || _lastAnalyzedVersion != _sqlVersion) return;
            int version = _sqlVersion;
            var cards = SuggestionCards.Where(card => !card.Suggestion.IsExperimental).ToArray();
            if (cards.Length == 0)
            {
                if (selectedRoutine)
                {
                    StatusMessage = Experimental?.HasOptions == true
                        ? "A rutinban nem találtunk automatikus átírást. A Javasolt SQL fülön opcionális változatokat próbálhatsz ki. A rutint nem módosítottuk."
                        : "A kiválasztott rutinban a jelenlegi szabályok nem találtak átírható részt. Ezért nem készült új SQL vagy összehasonlítás. A rutint nem módosítottuk.";
                    if (Experimental?.HasOptions == true && navigation == _navigationRevision) SelectedTabIndex = 3;
                    return;
                }
                await FetchPlanCoreAsync(true);
                if (!cancellation.IsCancellationRequested && version == _sqlVersion && connection == _databaseSession.Version && Plans.HasPlan)
                {
                    StatusMessage = "Nem készült automatikus átírás. Az eredeti SELECT mért terve és diagnosztikája megtekinthető.";
                    if (navigation == _navigationRevision) NavigationRequested?.Invoke("plans");
                }
                return;
            }
            foreach (var card in cards)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (version != _sqlVersion || connection != _databaseSession.Version) return;
                await MeasureCoreAsync(card, true);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            if (version != _sqlVersion || connection != _databaseSession.Version) return;
            int measured = cards.Count(c => c.HasMeasurement);
            StatusMessage = measured == cards.Length ? $"Az optimalizálás elkészült: {measured} változat eredményellenőrzéssel, futásidő- és terv-összehasonlítással."
                : $"{measured}/{cards.Length} változat mérése készült el. A többi változatnál a kártyán látható, mi akadályozta a mérést.";
            if (navigation == _navigationRevision) SelectedTabIndex = 1;
        }
        catch (OperationCanceledException)
        {
            if (workspace == _workspaceRevision) StatusMessage = "Az optimalizálás megszakítva. Az addig elkészült eredmények megmaradtak.";
        }
        finally
        {
            _quickWorkflowCancellation = null;
            RefreshAvailability();
        }
    }
}
