using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using System.IO;
using System.Windows.Input;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel : ViewModelBase
{
    public SqlKnowledgeViewModel Knowledge { get; } = new();
    public event Action<string>? NavigationRequested;
    public void OpenKnowledge(string ruleId) { if (Knowledge.OpenRule(ruleId)) NavigationRequested?.Invoke("knowledge"); }
    private readonly SqlRewriteService _rewriteService;
    private IReadOnlyList<SqlRewriteSuggestion> _rewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();
    private readonly FileDialogService _fileDialogService;
    private readonly ITextFileReader _textFileReader;
    private readonly DatabaseSession _databaseSession;
    private string _sqlText = string.Empty;
    private string _statusMessage = "Adj meg egy lekérdezést az SQL és rutin fülön, majd válaszd ki, mit szeretnél megnézni.";
    private readonly IAnalysisWorkflowService _workflow;
    private readonly IQuickOptimizationMeasurementService? _measurementService;
    private readonly IRoutineUpdateService _routineUpdateService;
    private CancellationTokenSource? _routineUpdateCancellation;
    private RoutineContext? _routineContext;
    private sealed record RoutineContext(DatabaseRoutine Routine, string Definition, string[] Values, long ConnectionVersion, long BrowserRevision, RoutineRewritePlan? Plan);
    private CancellationTokenSource? _measurementCancellation;
    private QuickOptimizationSuggestionViewModel? _measuringCard;
    private long _observedConnectionVersion;
    private bool _isAnalyzing;
    private bool _quickMeasurement;
    private int _sqlVersion;
    private int _selectedTabIndex;
    private int _inputSourceTabIndex;
    public int InputSourceTabIndex
    {
        get => _inputSourceTabIndex;
        set
        {
            if (_inputSourceTabIndex == value) return;
            _inputSourceTabIndex = value;
            OnPropertyChanged();
            RefreshAvailability();
        }
    }
    public IReadOnlyList<SqlRewriteSuggestion> RewriteSuggestions
    {
        get => _rewriteSuggestions;
        private set
        {
            ResetExperimental();
            _rewriteSuggestions = value;
            SuggestionCards = value.Select(s => new QuickOptimizationSuggestionViewModel(s, MeasureAsync, CancelMeasurement,
                _routineContext?.Plan is { } plan && plan.Suggestion == s ? plan.Update : null,
                _routineContext is { } context ? $"{ConnectionSummary} · {context.Routine.Signature}" : "",
                PreviewRoutine, ApplyRoutineAsync, CancelRoutineUpdate)).ToArray();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasRewriteSuggestions));
            OnPropertyChanged(nameof(SuggestionCards));
            RefreshAvailability();
        }
    }

    public RoutineBrowserViewModel RoutineBrowser { get; }
    public RoutineBatchViewModel RoutineBatch { get; }

    public bool HasRewriteSuggestions => RewriteSuggestions.Count > 0;
    public IReadOnlyList<QuickOptimizationSuggestionViewModel> SuggestionCards { get; private set; } = [];
    public bool IsMeasuring => _measurementCancellation is not null;
    public bool CanStartAnalysis => !IsRunningWorkflow && !IsMeasuring && !_isAnalyzing && _routineUpdateCancellation is null && _planCancellation is null;
    public bool CanRunSqlActions => InputSourceTabIndex != 2 && CanStartAnalysis;
    public bool QuickMeasurement
    {
        get => _quickMeasurement;
        set
        {
            if (_quickMeasurement == value || IsMeasuring)
                return;
            _quickMeasurement = value;
            OnPropertyChanged();
        }
    }

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (_selectedTabIndex == value)
                return;
            RecordScreenNavigation(_selectedTabIndex, value);
            _selectedTabIndex = value;
            _navigationRevision++;
            OnPropertyChanged();
        }
    }

    public QuickOptimizationViewModel(FileDialogService fileDialogService, ITextFileReader textFileReader, DatabaseSession databaseSession,
        IAnalysisWorkflowService workflow, SqlRewriteService rewriteService, IQuickOptimizationMeasurementService? measurementService = null,
        IRoutineCatalogService? routineCatalog = null, IRoutineUpdateService? routineUpdate = null,
        IRoutineScanCatalogService? routineScanCatalog = null, IDatabaseExplainService? explainService = null,
        QuickHistoryViewModel? history = null)
    {
        _fileDialogService = fileDialogService;
        _textFileReader = textFileReader;
        _databaseSession = databaseSession;
        _workflow = workflow;
        _rewriteService = rewriteService;
        _measurementService = measurementService;
        _routineUpdateService = routineUpdate ?? new PostgreSqlRoutineUpdateService();
        RoutineBrowser = new RoutineBrowserViewModel(routineCatalog ?? new PostgreSqlRoutineCatalogService(), databaseSession);
        RoutineBatch = new RoutineBatchViewModel(routineScanCatalog ?? new PostgreSqlRoutineCatalogService(), databaseSession, workflow, rewriteService, measurementService);
        RoutineBrowser.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(RoutineBrowser.Revision)) InvalidateRoutineContext(); };
        _observedConnectionVersion = databaseSession.Version;
        OpenSqlCommand = new AsyncRelayCommand(OpenSqlAsync);
        OptimizeCommand = new AsyncRelayCommand(OptimizeAsync);
        InitializeNavigation();
        InitializeWorkspaceCommands();
        InitializePlanAnalysis(explainService ?? new PostgreSqlExplainService());
        InitializeOfflineAnalysis();
        InitializeHistory(history ?? new QuickHistoryViewModel());
    }

    public ICommand OpenSqlCommand
    {
        get;
    }

    public ICommand OptimizeCommand
    {
        get;
    }


    public string SqlText
    {
        get => _sqlText;
        set
        {
            if (_sqlText == value)
                return;

            _sqlText = value ?? string.Empty;
            ResetForNewSql();
            StatusMessage = string.IsNullOrWhiteSpace(_sqlText)
                ? "Először adj meg egy SQL-lekérdezést."
                : "Az SQL megváltozott. Indítsd el az elemzést az aktuális javaslatokhoz.";
            SelectedTabIndex = 0;

            OnPropertyChanged();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (_statusMessage == value)
                return;

            _statusMessage = value;
            OnPropertyChanged();
        }
    }

    public string ConnectionSummary
    {
        get
        {
            if (!_databaseSession.HasConfiguration)
                return "Nincs kiválasztott adatbázis-kapcsolat.";

            var options = _databaseSession.GetConnectionDetails().Options;

            return $"Kijelölve: {options.Database} · {options.Host}:{options.Port} · séma: {options.Schema} · felhasználó: {options.Username}";
        }
    }

    public void RefreshConnectionStatus()
    {
        RoutineBrowser.RefreshConnection();
        RoutineBatch.RefreshConnection();
        OnPropertyChanged(nameof(ConnectionSummary));
        if (_observedConnectionVersion != _databaseSession.Version)
        {
            ResetExperimental();
            _observedConnectionVersion = _databaseSession.Version;
            ClearLiveAnalysis();
            InvalidateRoutineContext();
            CancelMeasurement();
            foreach (var card in SuggestionCards)
            {
                card.Comparison = null;
                card.MeasurementStatus = card.RoutineUpdateSucceeded
                    ? "A rutin módosítását már elmentettük. Új vizsgálathoz töltsd be újra a rutint."
                    : "A kapcsolat megváltozott. Ellenőrizd és mérd újra ezt a változatot.";
            }
            if (HasRewriteSuggestions)
                StatusMessage = "A kapcsolat megváltozott. A korábbi mérések érvényüket vesztették.";
        }
        RefreshAvailability();
    }

    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(IsMeasuring));
        OnPropertyChanged(nameof(IsRunningWorkflow));
        OnPropertyChanged(nameof(CanClearWorkspace));
        OnPropertyChanged(nameof(CanStartAnalysis));
        OnPropertyChanged(nameof(CanRunSqlActions));
        OnPropertyChanged(nameof(CanFetchPlan));
        OnPropertyChanged(nameof(IsFetchingPlan));
        foreach (var card in SuggestionCards)
        {
            card.CanMeasure = CanStartAnalysis && _databaseSession.HasConfiguration && _measurementService is not null;
            card.CanPreviewRoutine = CanStartAnalysis && IsCurrentRoutine(card) && !card.RoutineUpdateFinished;
            card.CanApplyRoutine = card.CanPreviewRoutine && card.ShowRoutinePreview &&
                card.Comparison?.Suggestion == card.Suggestion && card.Comparison.MetadataCheck.BlocksExecution == false &&
                card.Comparison.Execution?.ResultCheck is { Status: ResultCheckStatus.MatchingRows, OriginalRows: > 0, SuggestedRows: > 0 };
        }
    }

    private void RefreshRoutineMeasurementStatus(QuickOptimizationSuggestionViewModel card)
    {
        if (!IsCurrentRoutine(card) || card.RoutineUpdateFinished || card.IsApplyingRoutine || card.IsMeasuring) return;
        card.RoutineUpdateStatus = card.Comparison switch
        {
            { MetadataCheck.BlocksExecution: true } => "A módosítás egy feltétele nem teljesül. Nézd meg az ellenőrzés eredményét.",
            { Execution.ResultCheck: { Status: ResultCheckStatus.MatchingRows, OriginalRows: > 0, SuggestedRows: > 0 } } =>
                card.ShowRoutinePreview
                    ? "Az ellenőrzés kész. Nézd át a definíciót, majd az Alkalmazás az adatbázison gombbal mentheted."
                    : "Az ellenőrzés kész. A Rutinmódosítás előnézete gombbal nézheted át és mentheted a változtatást.",
            { Execution.ResultCheck.BothEmpty: true } => "A lekérdezések nem adtak vissza sort. Adj meg olyan tesztértéket, amellyel ellenőrizhető az eredmény.",
            { Execution.ResultCheck.Status: ResultCheckStatus.Different } => "Az eredmények eltérnek, ezért ezt a változatot nem lehet a rutinba menteni.",
            { Execution: not null } => "Az eredmények egyezését nem sikerült igazolni. A rutin módosítása még nem alkalmazható.",
            _ => "Az alkalmazáshoz előbb ellenőrizd és mérd meg ezt a változatot."
        };
    }

    private bool IsCurrentRoutine(QuickOptimizationSuggestionViewModel card) => _routineContext is { } context &&
        context.ConnectionVersion == _databaseSession.Version && context.BrowserRevision == RoutineBrowser.Revision &&
        card.RoutineUpdate is not null && card.RoutineUpdate == context.Plan?.Update && SuggestionCards.Contains(card);

    private void InvalidateRoutineContext()
    {
        bool hadContext = _routineContext is not null;
        _routineContext = null;
        if (hadContext) { _sqlVersion++; CancelMeasurement(); }
        if (_analysisSource == "routine") ClearLiveAnalysis();
        CancelRoutineUpdate();
        foreach (var card in SuggestionCards.Where(c => c.HasRoutineUpdate && !c.RoutineUpdateFinished))
        {
            card.ShowRoutinePreview = false;
            card.RoutineUpdateStatus = "A forrás, a paraméterek vagy a kapcsolat megváltozott. A módosításhoz készíts új rutinelemzést.";
        }
        if (hadContext)
        {
            foreach (var card in SuggestionCards)
            {
                card.CanApplyRoutine = card.CanPreviewRoutine = card.CanMeasure = false;
                card.Comparison = null;
            }
            RewriteSuggestions = [];
        }
        RefreshAvailability();
    }

    private void PreviewRoutine(QuickOptimizationSuggestionViewModel card)
    {
        RefreshConnectionStatus();
        if (!card.CanPreviewRoutine) return;
        card.ShowRoutinePreview = !card.ShowRoutinePreview;
        RefreshAvailability();
        RefreshRoutineMeasurementStatus(card);
    }

    public void CancelRoutineUpdate() => _routineUpdateCancellation?.Cancel();

    private async Task ApplyRoutineAsync(QuickOptimizationSuggestionViewModel card)
    {
        RefreshConnectionStatus();
        if (!card.CanApplyRoutine || !IsCurrentRoutine(card)) return;
        var (options, password) = _databaseSession.GetConnectionDetails();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        _routineUpdateCancellation = cancellation;
        card.IsApplyingRoutine = true;
        card.RoutineUpdateSucceeded = false;
        card.RoutineUpdateStatus = "A definíció ellenőrzése és alkalmazása tranzakcióban…";
        StatusMessage = "A rutin módosításának mentése folyamatban…";
        RefreshAvailability();
        try
        {
            await _routineUpdateService.ApplyAsync(options, password, card.RoutineUpdate!, cancellation.Token);
            card.RoutineUpdateFinished = true;
            card.RoutineUpdateSucceeded = true;
            _routineContext = null;
            card.MeasurementStatus = "Az ellenőrzés kész, a rutin módosítását elmentettük.";
            card.RoutineUpdateStatus = "A rutin módosítása sikeres, a tranzakció véglegesítve (COMMIT). Újabb módosításhoz töltsd be újra a rutint.";
        }
        catch (RoutineCommitUncertainException ex)
        {
            DiagnosticLog.Default.Write("QuickOptimization.RoutineCommit", ex);
            card.RoutineUpdateFinished = true;
            _routineContext = null;
            card.RoutineUpdateStatus = ex.Message;
        }
        catch (OperationCanceledException)
        {
            card.RoutineUpdateStatus = "A módosítás megszakadt; a tranzakció nem lett véglegesítve.";
        }
        catch (InvalidOperationException ex)
        {
            card.RoutineUpdateFinished = true;
            _routineContext = null;
            card.RoutineUpdateStatus = ex.Message;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("QuickOptimization.RoutineUpdate", ex);
            card.RoutineUpdateStatus = "A módosítás nem sikerült, a tranzakció nem lett véglegesítve. Ellenőrizd a jogosultságokat és a kapcsolatot; a részleteket a napló tartalmazza.";
        }
        finally
        {
            // A mentés eredménye akkor is látható marad, ha közben megváltozott a kijelölt kapcsolat vagy az SQL.
            string outcome = card.RoutineUpdateStatus;
            card.IsApplyingRoutine = false;
            _routineUpdateCancellation = null;
            RefreshConnectionStatus();
            card.RoutineUpdateStatus = outcome;
            StatusMessage = $"{card.RoutineTarget}: {outcome}";
        }
    }

    public void CancelMeasurement()
    {
        if (_measurementCancellation is null || _measurementCancellation.IsCancellationRequested)
            return;
        _measurementCancellation.Cancel();
        if (_measuringCard is { } card)
        {
            card.CanCancel = false;
            card.MeasurementStatus = "A mérés megszakítása…";
        }
    }

    private Task MeasureAsync(QuickOptimizationSuggestionViewModel card) => MeasureCoreAsync(card, false);

    private async Task MeasureCoreAsync(QuickOptimizationSuggestionViewModel card, bool fromWorkflow)
    {
        RefreshConnectionStatus();
        if ((!card.CanMeasure && !(fromWorkflow && WorkflowCanRun)) || !SuggestionCards.Contains(card) || _measurementService is null)
            return;
        _cancelOffline?.Invoke();
        var (options, password) = _databaseSession.GetConnectionDetails();
        int sqlVersion = _sqlVersion, navigation = _navigationRevision;
        long connectionVersion = _databaseSession.Version;
        int pairs = QuickMeasurement ? 3 : 5;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(fromWorkflow ? _quickWorkflowCancellation!.Token : CancellationToken.None);
        var token = cancellation.Token;
        _measurementCancellation = cancellation;
        _measuringCard = card;
        card.Comparison = null;
        card.IsMeasuring = card.CanCancel = true;
        card.MeasurementStatus = "Az ellenőrzés és mérés előkészítése…";
        if (card.HasRoutineUpdate && !card.RoutineUpdateFinished)
            card.RoutineUpdateStatus = "Az ellenőrzés és mérés folyamatban van…";
        StatusMessage = "Az ellenőrzés és mérés folyamatban van. A részleteket a kiválasztott kártya mutatja.";
        RefreshAvailability();

        bool IsCurrent() => _measurementCancellation == cancellation && sqlVersion == _sqlVersion &&
            connectionVersion == _databaseSession.Version && SuggestionCards.Contains(card);
        var progress = new Progress<string>(message =>
        {
            if (IsCurrent() && !token.IsCancellationRequested)
                card.MeasurementStatus = message;
        });
        try
        {
            var result = await _measurementService.MeasureAsync(card.Suggestion, options, password, pairs, progress, token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrent())
                return;
            card.Comparison = result;
            ViewComparison(result, _routineContext is null ? "live" : "routine");
            await RecordCurrentAsync();
            if (!IsCurrent() || token.IsCancellationRequested) return;
            card.MeasurementStatus = "Az ellenőrzés és mérés befejeződött.";
            if (!fromWorkflow && navigation == _navigationRevision) SelectedTabIndex = 1;
        }
        catch (OperationCanceledException)
        {
            if (IsCurrent())
                card.MeasurementStatus = token.IsCancellationRequested ? "A mérés megszakítva. Újraindíthatod."
                    : "A mérés túllépte az időkorlátot. Újraindíthatod.";
        }
        catch (RewriteMetadataException ex)
        {
            if (IsCurrent())
                card.MeasurementStatus = $"A mérés nem indítható: {ex.Check.Description}";
        }
        catch (DatabaseOperationException ex)
        {
            if (IsCurrent())
                card.MeasurementStatus = ex.Message;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("QuickOptimization.Measurement", ex);
            if (IsCurrent())
                card.MeasurementStatus = "Az ellenőrzés és mérés nem sikerült. Ellenőrizd a kapcsolatot és a lekérdezést; a részleteket a napló tartalmazza.";
        }
        finally
        {
            if (IsCurrent())
                StatusMessage = $"{SuggestionCards.Count} SQL-változat; {SuggestionCards.Count(c => c.HasMeasurement)} változathoz készült ellenőrzés és mérés. Az értékelés a kártyákon olvasható.";
            card.IsMeasuring = card.CanCancel = false;
            _measurementCancellation = null;
            _measuringCard = null;
            RefreshConnectionStatus();
            RefreshRoutineMeasurementStatus(card);
        }
    }

    private Task OpenSqlAsync()
    {
        var path = _fileDialogService.SelectSqlFile();
        return path is null ? Task.CompletedTask : LoadSqlAsync(path);
    }

    public async Task LoadSqlAsync(string path)
    {
        int request = ++_sqlFileLoad, version = _sqlVersion;
        try
        {
            StatusMessage = "SQL-fájl betöltése…";
            string content = await _textFileReader.ReadAsync(path);
            if (request != _sqlFileLoad || version != _sqlVersion) return;
            if (string.IsNullOrWhiteSpace(content)) { StatusMessage = "A kiválasztott fájl üres. A korábbi SQL megmaradt."; return; }
            if (SqlText == content) ResetForNewSql();
            else SqlText = content;
            InputSourceTabIndex = 0;
            SelectedTabIndex = 0;
            StatusMessage = $"Betöltve: {Path.GetFileName(path)} ({content.Length:N0} karakter). Az SQL a szerkesztőben látható.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            if (request == _sqlFileLoad && version == _sqlVersion) StatusMessage = ex is UnauthorizedAccessException ? "Nincs jogosultság a fájl olvasásához." : "Nem sikerült beolvasni az SQL-fájlt. Ellenőrizd az elérhetőségét és a szövegkódolását.";
        }
    }

    private Task OptimizeAsync() => AnalyzeSqlCoreAsync(false);

    private async Task AnalyzeSqlCoreAsync(bool fromWorkflow)
    {
        if (!CanStartAnalysis && !(fromWorkflow && WorkflowCanRun))
            return;
        _lastAnalyzedVersion = -1;
        _cancelOffline?.Invoke();
        RewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();
        if (!fromWorkflow) SelectedTabIndex = 0;
        if (InputSourceTabIndex == 2)
        {
            try
            {
                SqlText = SqlDisplayFormatter.Format(RoutineBrowser.BuildAnalysisSql());
                var routine = RoutineBrowser.SelectedRoutine!;
                string definition = RoutineBrowser.Definition;
                string[] values = RoutineBrowser.Parameters.Select(p => p.SqlValue).ToArray();
                var plan = RoutineRewritePlan.Create(routine, definition, values);
                _routineContext = new(routine, definition, values, _databaseSession.Version, RoutineBrowser.Revision, plan);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
            {
                StatusMessage = ex.Message;
                return;
            }
        }
        if (string.IsNullOrWhiteSpace(SqlText))
        {
            StatusMessage = "Először adj meg egy SQL-lekérdezést.";
            return;
        }

        if (!_databaseSession.HasConfiguration)
        {
            StatusMessage = "Az optimalizáláshoz válassz adatbázis-kapcsolatot.";
            return;
        }

        string sql = SqlText;
        int version = _sqlVersion, workspaceRevision = _workspaceRevision, navigation = _navigationRevision;
        long connectionVersion = _databaseSession.Version;

        StatusMessage = "Az SQL feldolgozása és a szabályok ellenőrzése…";
        _isAnalyzing = true;
        RefreshAvailability();

        try
        {
            var analysis = await _workflow.AnalyzeSqlAsync(sql, fromWorkflow ? _quickWorkflowCancellation!.Token : CancellationToken.None);

            if (workspaceRevision != _workspaceRevision || fromWorkflow && (_quickWorkflowCancellation!.IsCancellationRequested || connectionVersion != _databaseSession.Version)) return;
            if (version != _sqlVersion)
            {
                StatusMessage =
                    "Az SQL közben megváltozott. Indítsd újra az elemzést.";
                return;
            }

            if (!analysis.Summary.IsSuccess)
            {
                StatusMessage =
                    $"Az SQL nem dolgozható fel: {analysis.Summary.ErrorMessage}";
                return;
            }

            if (analysis.Summary.Statements.Count == 0)
            {
                StatusMessage = "A szöveg nem tartalmaz elemezhető SQL-utasítást.";
                return;
            }

            if (analysis.Summary.Statements.Count != 1)
            {
                StatusMessage = "Az elemzés elkészült, de az automatikus átíráshoz most egyetlen SQL-utasítást adj meg.";
                return;
            }

            var statement = analysis.Summary.Statements[0];
            if (statement.StatementType != "SELECT")
            {
                StatusMessage = "Az automatikus átírás jelenleg SELECT lekérdezésekhez érhető el.";
                return;
            }

            StatusMessage = "Az átírási lehetőségek összegyűjtése…";
            var context = _routineContext;
            var suggestions = context?.Plan is { } routinePlan ? new[] { routinePlan.Suggestion }
                : await Task.Run(() => _rewriteService.SuggestCombinedStatement(sql, statement));

            if (workspaceRevision != _workspaceRevision || fromWorkflow && (_quickWorkflowCancellation!.IsCancellationRequested || connectionVersion != _databaseSession.Version)) return;
            if (version != _sqlVersion)
            {
                StatusMessage = "Az SQL közben megváltozott. Indítsd újra az elemzést.";
                return;
            }

            RewriteSuggestions = suggestions;
            ShowSqlAnalysis(analysis, sql, context is null ? "live" : "routine");
            RefreshExperimental(analysis, sql);
            _lastAnalyzedVersion = version;
            StatusMessage = suggestions.Count == 0
                ? Experimental?.HasOptions == true
                    ? "Automatikus SQL-javaslat nem készült. Az alábbi opcionális átírásokból választhatsz."
                    : "Az elemzés elkészült. A jelenlegi szabályok és rendelkezésre álló adatok alapján nem készült átírási javaslat."
                : $"Az elemzés elkészült. {analysis.Findings.Count} megfigyelés és {suggestions.Count} SQL-változat készült. Eredményellenőrzés és mérés még nem történt.";
            if (context is not null)
                StatusMessage += context.Plan is not null
                    ? " A rutinmódosításhoz az eredeti paramétereket megőrző átírások szerepelnek a javaslatban."
                    : suggestions.Count > 0
                        ? " Ez a javaslat a megadott tesztértékekhez készült; a rutin definíciójába nem menthető vissza."
                        : " A rutin definíciója változatlan maradt.";
            if (!fromWorkflow && navigation == _navigationRevision) SelectedTabIndex = 3;
            await RecordCurrentAsync();
        }
        catch (Exception ex)
        {
            SqlPlanVisualizer.Infrastructure.Diagnostics.DiagnosticLog.Default
                .Write("QuickOptimization.SqlAnalysis", ex);

            if (workspaceRevision != _workspaceRevision) return;
            StatusMessage = version == _sqlVersion
                ? "Az SQL elemzése nem sikerült. A részleteket a napló tartalmazza."
                : "Az SQL közben megváltozott. Indítsd újra az elemzést.";
        }
        finally
        {
            _isAnalyzing = false;
            RefreshAvailability();
        }
    }
}
