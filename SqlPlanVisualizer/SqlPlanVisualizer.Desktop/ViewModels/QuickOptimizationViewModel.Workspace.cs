using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private CancellationTokenSource? _quickWorkflowCancellation;
    private int _workspaceRevision, _sqlFileLoad, _navigationRevision, _lastAnalyzedVersion = -1;
    public bool IsRunningWorkflow => _quickWorkflowCancellation is not null;
    private bool WorkflowCanRun => IsRunningWorkflow && !_quickWorkflowCancellation!.IsCancellationRequested && !IsMeasuring && !_isAnalyzing && !RoutineBatch.IsBusy && _planCancellation is null && _databaseSession.HasConfiguration;
    public bool CanClearWorkspace => !RoutineBatch.IsApplying;
    public bool CanChangeConnection => !RoutineBatch.IsApplying;
    public ICommand OptimizeAndMeasureCommand { get; private set; } = null!;
    public ICommand OptimizeSelectedRoutineCommand { get; private set; } = null!;
    public ICommand ClearWorkspaceCommand { get; private set; } = null!;
    public ICommand CancelAllCommand { get; private set; } = null!;

    /// <summary>A fő gombokat az egyedi és összetett munkafolyamatokhoz rendeli.</summary>
    private void InitializeWorkspaceCommands()
    {
        OptimizeAndMeasureCommand = new AsyncRelayCommand(OptimizeAndMeasureAsync);
        OptimizeSelectedRoutineCommand = new AsyncRelayCommand(OptimizeSelectedRoutineAsync);
        ClearWorkspaceCommand = new RelayCommand(ClearWorkspace);
        CancelAllCommand = new RelayCommand(CancelAll);
    }

    /// <summary>SQL-változáskor megszakítja az előző munkát és eltávolítja az érvényét vesztett elemzést, terveket és javaslatokat.</summary>
    private void ResetForNewSql()
    {
        _analysisCancellation?.Cancel();
        _sqlVersion++;
        _lastAnalyzedVersion = -1;
        CancelMeasurement(); CancelPlan();
        RoutineBatch.Cancel();
        Offline.Cancel();
        Plans.Clear(); Diagnostics.Clear();
        _analysis.Clear(AnalysisSource.Live);
        PublishRewriteSuggestions([]);
    }

    /// <summary>Minden aktív részfolyamatnak megszakítást jelez, a már elkészült eredményeket nem törli.</summary>
    public void CancelAll()
    {
        _analysisCancellation?.Cancel();
        _quickWorkflowCancellation?.Cancel();
        _sqlVersion++;
        CancelMeasurement(); CancelPlan();
        RoutineBrowser.Cancel(); RoutineBatch.Cancel(); Offline.Cancel();
        StatusMessage = "A folyamat megszakítása…";
    }

    /// <summary>A szerkesztőt és a munkamenet eredményeit üríti; a kapcsolat és a lemezre mentett előzmények megmaradnak.</summary>
    public void ClearWorkspace()
    {
        if (!CanClearWorkspace) return;
        _workspaceRevision++; _sqlFileLoad++;
        CancelAll();
        SqlText = "";
        PublishRewriteSuggestions([]);
        RoutineBrowser.Reset(); RoutineBatch.Reset(); Offline.Reset();
        Plans.Clear(); Diagnostics.Clear();
        _analysis.Clear(AnalysisSource.Live); _lastAnalyzedVersion = -1;
        SelectedScreen = Screen.Input;
        InputSourceTabIndex = InputSource.Sql;
        ResetNavigationHistory();
        StatusMessage = "Az elemzési felület üres. A kiválasztott kapcsolat és a mentett előzmények megmaradtak.";
        RefreshAvailability();
    }

    /// <summary>Az egyedileg kiválasztott rutint átadja a közös rutinos munkamenetnek, és annak vizsgálati nézetére lép.</summary>
    private async Task OptimizeSelectedRoutineAsync()
    {
        RefreshConnectionStatus();
        if (!CanStartAnalysis || InputSourceTabIndex != InputSource.Routine) return;
        if (RoutineBrowser.SelectedRoutine is not { } routine || !RoutineBrowser.HasDefinition || !RoutineBrowser.CanPrepareAnalysis)
        {
            StatusMessage = RoutineBrowser.AnalysisHint;
            return;
        }
        var source = new SqlPlanVisualizer.Core.Interfaces.RoutineSource(routine, RoutineBrowser.Definition);
        ResetForNewSql();
        int workspace = _workspaceRevision, version = _sqlVersion, navigation = _navigationRevision;
        long connection = _databaseSession.Version;
        await RoutineBatch.LoadSelectedAsync(source);
        if (workspace != _workspaceRevision || version != _sqlVersion || connection != _databaseSession.Version || RoutineBatch.Items.Count == 0) return;
        if (navigation == _navigationRevision) SelectedScreen = Screen.Routines;
        StatusMessage = RoutineBatch.Status;
    }

    /// <summary>Egymás után előkészíti és megméri az automatikus javaslatokat; javaslat nélkül az eredeti tervet kéri le.</summary>
    public async Task OptimizeAndMeasureAsync()
    {
        RefreshConnectionStatus();
        if (!CanStartAnalysis) return;
        if (InputSourceTabIndex == InputSource.Routine)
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
                await FetchPlanCoreAsync(true);
                if (!cancellation.IsCancellationRequested && version == _sqlVersion && connection == _databaseSession.Version && Plans.HasPlan)
                {
                    StatusMessage = "Nem készült automatikus átírás. Az eredeti SELECT mért terve és diagnosztikája megtekinthető.";
                    if (navigation == _navigationRevision) NavigationRequested?.Invoke(Screen.Plans);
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
            if (navigation == _navigationRevision) SelectedScreen = Screen.Results;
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
