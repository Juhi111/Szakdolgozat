using CommunityToolkit.Mvvm.ComponentModel;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using CommunityToolkit.Mvvm.Input;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using System.IO;
using System.Windows.Input;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>A fő munkaterület koordinátora: a parancsokból szolgáltatáshívás, majd kötésekkel megjelenített eredmény lesz.</summary>
public partial class QuickOptimizationViewModel : ObservableObject
{
    public SqlKnowledgeViewModel Knowledge { get; } = new();
    public event Action<Screen>? NavigationRequested;
    public void OpenKnowledge(string ruleId) { if (Knowledge.OpenRule(ruleId)) NavigationRequested?.Invoke(Screen.Knowledge); }
    private readonly SqlRewriteService _rewriteService;
    private readonly ISqlRewritePreparationService? _sqlPreparation;
    private CancellationTokenSource? _analysisCancellation;
    private readonly FileDialogService _fileDialogService;
    private readonly ITextFileReader _textFileReader;
    private readonly DatabaseSession _databaseSession;
    private string _sqlText = string.Empty;
    private string _statusMessage = "Adj meg egy lekérdezést az SQL és rutin fülön, majd válaszd ki, mit szeretnél megnézni.";
    private readonly IAnalysisWorkflowService _workflow;
    private readonly IQuickOptimizationMeasurementService? _measurementService;
    private CancellationTokenSource? _measurementCancellation;
    private QuickOptimizationSuggestionViewModel? _measuringCard;
    private long _observedConnectionVersion;
    private bool _isAnalyzing;
    // Az await után csak azonos SQL-verzióhoz tartozó eredmény kerülhet a felületre.
    private int _sqlVersion;
    private Screen _selectedScreen;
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
    public IReadOnlyList<SqlRewriteSuggestion> RewriteSuggestions { get; private set; } = [];

    /// <summary>Új javaslatkártyákat készít a mérési visszahívásokkal, majd értesíti a kötéseket.</summary>
    private void PublishRewriteSuggestions(IReadOnlyList<SqlRewriteSuggestion> suggestions, bool offline = false)
    {
        ResetExperimental();
        RewriteSuggestions = suggestions;
        SuggestionCards = suggestions.Select(s => new QuickOptimizationSuggestionViewModel(s, MeasureAsync, CancelMeasurement, _fileDialogService.SelectSqlSavePath, offline)).ToArray();
        OnPropertyChanged(nameof(RewriteSuggestions));
        OnPropertyChanged(nameof(HasRewriteSuggestions));
        OnPropertyChanged(nameof(SuggestionCards));
        RefreshAvailability();
    }

    public RoutineBrowserViewModel RoutineBrowser { get; }
    public RoutineBatchViewModel RoutineBatch { get; }

    public bool HasRewriteSuggestions => RewriteSuggestions.Count > 0;
    public IReadOnlyList<QuickOptimizationSuggestionViewModel> SuggestionCards { get; private set; } = [];
    public bool IsMeasuring => _measurementCancellation is not null;
    private bool IsSqlBusy => IsRunningWorkflow || IsMeasuring || _isAnalyzing || _planCancellation is not null;
    public bool CanStartAnalysis => !IsSqlBusy && !RoutineBatch.IsBusy;
    public bool CanRunSqlActions => InputSourceTabIndex != InputSource.Routine && CanStartAnalysis;
    public Screen SelectedScreen
    {
        get => _selectedScreen;
        set
        {
            if (_selectedScreen == value)
                return;
            RecordScreenNavigation(_selectedScreen, value);
            _selectedScreen = value;
            _navigationRevision++;
            OnPropertyChanged();
        }
    }

    /// <summary>A közös szolgáltatásokat a résznézetekhez és parancsokhoz köti; itt még nem indít adatbázis-műveletet.</summary>
    public QuickOptimizationViewModel(FileDialogService fileDialogService, ITextFileReader textFileReader, DatabaseSession databaseSession,
        IAnalysisWorkflowService workflow, SqlRewriteService rewriteService, IQuickOptimizationMeasurementService? measurementService = null,
        IRoutineCatalogService? routineCatalog = null,
        IRoutineCatalogService? routineScanCatalog = null, IDatabaseExplainService? explainService = null,
        QuickHistoryViewModel? history = null, IRoutineOptimizationService? routineOptimization = null,
        ISqlRewritePreparationService? sqlPreparation = null)
    {
        _fileDialogService = fileDialogService;
        _textFileReader = textFileReader;
        _databaseSession = databaseSession;
        _workflow = workflow;
        _rewriteService = rewriteService;
        _sqlPreparation = sqlPreparation;
        _measurementService = measurementService;
        var routineService = routineOptimization ?? new RoutineOptimizationService();
        var defaultCatalog = new PostgreSqlRoutineCatalogService();
        RoutineBrowser = new RoutineBrowserViewModel(routineCatalog ?? defaultCatalog, databaseSession, routineService);
        RoutineBatch = new RoutineBatchViewModel(routineScanCatalog ?? defaultCatalog, databaseSession, routineService);
        RoutineBatch.PlansRequested = OpenRoutinePlansAsync;
        RoutineBatch.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RoutineBatch.IsBusy) or nameof(RoutineBatch.IsApplying)) RefreshAvailability();
            if (e.PropertyName == nameof(RoutineBatch.Status) && SelectedScreen == Screen.Routines) StatusMessage = RoutineBatch.Status;
        };
        _observedConnectionVersion = databaseSession.Version;
        OpenSqlCommand = new AsyncRelayCommand(OpenSqlAsync);
        OptimizeCommand = new AsyncRelayCommand(OptimizeAsync);
        InitializeNavigation();
        InitializeWorkspaceCommands();
        InitializePlanAnalysis(explainService ?? new PostgreSqlExplainService());
        InitializeOfflineAnalysis();
        InitializeHistory(history ?? new QuickHistoryViewModel());
    }

    public ICommand OpenSqlCommand { get; }

    public ICommand OptimizeCommand { get; }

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
            SelectedScreen = Screen.Input;

            OnPropertyChanged();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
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

    /// <summary>Kapcsolatváltáskor leállítja a régi kéréseket és érvényteleníti az előző adatbázison készült méréseket.</summary>
    public void RefreshConnectionStatus()
    {
        RoutineBrowser.RefreshConnection();
        RoutineBatch.RefreshConnection();
        OnPropertyChanged(nameof(ConnectionSummary));
        if (_observedConnectionVersion != _databaseSession.Version)
        {
            _analysisCancellation?.Cancel();
            ResetExperimental();
            _observedConnectionVersion = _databaseSession.Version;
            ClearLiveAnalysis();
            CancelMeasurement();
            foreach (var card in SuggestionCards.Where(c => c.SupportsMeasurement))
            {
                card.Comparison = null;
                card.MeasurementStatus = "A kapcsolat megváltozott. Ellenőrizd és mérd újra ezt a változatot.";
            }
            if (SuggestionCards.Any(c => c.SupportsMeasurement))
                StatusMessage = "A kapcsolat megváltozott. A korábbi mérések érvényüket vesztették.";
        }
        RefreshAvailability();
    }

    /// <summary>Az SQL- és rutinműveletek foglaltsága alapján frissíti a gombok engedélyezését.</summary>
    private void RefreshAvailability()
    {
        RoutineBatch.IsBlockedBySql = IsSqlBusy;
        OnPropertyChanged(nameof(IsMeasuring));
        OnPropertyChanged(nameof(IsRunningWorkflow));
        OnPropertyChanged(nameof(CanClearWorkspace));
        OnPropertyChanged(nameof(CanChangeConnection));
        OnPropertyChanged(nameof(CanStartAnalysis));
        OnPropertyChanged(nameof(CanRunSqlActions));
        OnPropertyChanged(nameof(CanFetchPlan));
        OnPropertyChanged(nameof(IsFetchingPlan));
        foreach (var card in SuggestionCards)
        {
            card.CanMeasure = card.SupportsMeasurement && CanStartAnalysis && _databaseSession.HasConfiguration && _measurementService is not null;
        }
    }

    /// <summary>Jelzi a mérés megszakítását; a tényleges befejezést az aszinkron mérési metódus kezeli.</summary>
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

    /// <summary>Egy javaslatot ellenőriz és mér; csak a változatlan SQL-hez, kapcsolathoz és kártyához tartozó eredményt jeleníti meg.</summary>
    private async Task MeasureCoreAsync(QuickOptimizationSuggestionViewModel card, bool fromWorkflow)
    {
        if (!card.SupportsMeasurement) return;
        RefreshConnectionStatus();
        if ((!card.CanMeasure && !(fromWorkflow && WorkflowCanRun)) || !SuggestionCards.Contains(card) || _measurementService is null)
            return;
        CancelRoutinePlans();
        Offline.Cancel();
        var (options, password) = _databaseSession.GetConnectionDetails();
        int sqlVersion = _sqlVersion, navigation = _navigationRevision;
        long connectionVersion = _databaseSession.Version;
        const int pairs = RewriteMeasurementPolicy.DefaultPairs;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(fromWorkflow ? _quickWorkflowCancellation!.Token : CancellationToken.None);
        var token = cancellation.Token;
        _measurementCancellation = cancellation;
        _measuringCard = card;
        card.Comparison = null;
        card.IsMeasuring = card.CanCancel = true;
        card.MeasurementStatus = "Az ellenőrzés és mérés előkészítése…";
        StatusMessage = "Az ellenőrzés és mérés folyamatban van. A részleteket a kiválasztott kártya mutatja.";
        RefreshAvailability();

        bool IsCurrent() => _measurementCancellation == cancellation && sqlVersion == _sqlVersion &&
            connectionVersion == _databaseSession.Version && SuggestionCards.Contains(card);
        try
        {
            SqlRewriteComparison result;
            using (var progress = new OperationProgress<string>(message =>
            {
                if (IsCurrent() && !token.IsCancellationRequested)
                    card.MeasurementStatus = message;
            }))
                result = await _measurementService.MeasureAsync(card.Suggestion, options, password, pairs, progress, token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrent())
                return;
            card.Comparison = result;
            ViewComparison(result);
            await RecordCurrentAsync();
            if (!IsCurrent() || token.IsCancellationRequested) return;
            card.MeasurementStatus = "Az ellenőrzés és mérés befejeződött.";
            if (!fromWorkflow && navigation == _navigationRevision) SelectedScreen = Screen.Results;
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
        }
    }

    /// <summary>A fájlválasztó eredményét a közös, verzióellenőrzött betöltési útvonalnak adja át.</summary>
    private Task OpenSqlAsync()
    {
        var path = _fileDialogService.SelectSqlFile();
        return path is null ? Task.CompletedTask : LoadSqlAsync(path);
    }

    /// <summary>Beolvassa a fájlt; közben történt szerkesztés vagy újabb betöltés esetén elveti a késői választ.</summary>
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
            InputSourceTabIndex = InputSource.Sql;
            SelectedScreen = Screen.Input;
            StatusMessage = $"Betöltve: {Path.GetFileName(path)} ({content.Length:N0} karakter). Az SQL a szerkesztőben látható.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException)
        {
            if (request == _sqlFileLoad && version == _sqlVersion) StatusMessage = ex is UnauthorizedAccessException ? "Nincs jogosultság a fájl olvasásához." : "Nem sikerült beolvasni az SQL-fájlt. Ellenőrizd az elérhetőségét és a szövegkódolását.";
        }
    }

    private Task OptimizeAsync() => InputSourceTabIndex == InputSource.Routine ? OptimizeSelectedRoutineAsync() : AnalyzeSqlCoreAsync(false);

    /// <summary>Feldolgozza az egyetlen SELECT-et, elkészíti az átírásokat, majd publikálja a megfigyeléseket és kártyákat.</summary>
    private async Task AnalyzeSqlCoreAsync(bool fromWorkflow)
    {
        if (!CanStartAnalysis && !(fromWorkflow && WorkflowCanRun))
            return;
        CancelRoutinePlans();
        _lastAnalyzedVersion = -1;
        Offline.Cancel();
        PublishRewriteSuggestions([]);
        if (!fromWorkflow) SelectedScreen = Screen.Input;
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
        var (options, password) = _databaseSession.GetConnectionDetails();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(fromWorkflow ? _quickWorkflowCancellation!.Token : CancellationToken.None);
        _analysisCancellation = cancellation;
        var token = cancellation.Token;

        StatusMessage = "Az SQL feldolgozása és a szabályok ellenőrzése…";
        _isAnalyzing = true;
        RefreshAvailability();

        bool CanPublishAnalysis()
        {
            if (workspaceRevision != _workspaceRevision || token.IsCancellationRequested || connectionVersion != _databaseSession.Version)
                return false;
            if (version == _sqlVersion) return true;
            StatusMessage = "Az SQL közben megváltozott. Indítsd újra az elemzést.";
            return false;
        }

        try
        {
            var analysis = await _workflow.AnalyzeSqlAsync(sql, token);

            if (!CanPublishAnalysis()) return;

            if (!analysis.Summary.IsSuccess)
            {
                StatusMessage =
                    $"Az SQL nem dolgozható fel: {analysis.Summary.ErrorMessage}";
                return;
            }

            if (analysis.Summary.Statements.Count != 1)
            {
                StatusMessage = analysis.Summary.Statements.Count == 0
                    ? "A szöveg nem tartalmaz elemezhető SQL-utasítást."
                    : "Az elemzés elkészült, de az automatikus átíráshoz most egyetlen SQL-utasítást adj meg.";
                return;
            }

            var statement = analysis.Summary.Statements[0];
            if (statement.StatementType != "SELECT")
            {
                StatusMessage = "Az automatikus átírás jelenleg SELECT lekérdezésekhez érhető el.";
                return;
            }

            StatusMessage = "Az átírási lehetőségek összegyűjtése…";
            var prepared = _sqlPreparation is null
                ? new SqlRewritePreparationResult(await Task.Run(() => _rewriteService.SuggestCombinedStatement(sql, statement, token), token), [])
                : await _sqlPreparation.SuggestAsync(sql, statement, options, password, token);
            var suggestions = prepared.Suggestions;

            if (!CanPublishAnalysis()) return;

            PublishRewriteSuggestions(suggestions);
            ShowSqlAnalysis(analysis, sql, AnalysisSource.Live);
            RefreshExperimental(sql);
            _lastAnalyzedVersion = version;
            StatusMessage = suggestions.Count == 0
                ? Experimental?.HasOptions == true
                    ? "Automatikus SQL-javaslat nem készült. Az alábbi opcionális átírásokból választhatsz."
                    : "Az elemzés elkészült. A jelenlegi szabályok és rendelkezésre álló adatok alapján nem készült átírási javaslat."
                : $"Az elemzés elkészült. {analysis.Findings.Count} megfigyelés és {suggestions.Count} SQL-változat készült. Eredményellenőrzés és mérés még nem történt.";
            if (prepared.Notices.Count > 0) StatusMessage += " " + string.Join(" ", prepared.Notices);
            if (!fromWorkflow && navigation == _navigationRevision) SelectedScreen = Screen.Suggestions;
            await RecordCurrentAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (workspaceRevision == _workspaceRevision && version == _sqlVersion && connectionVersion == _databaseSession.Version)
                StatusMessage = "Az SQL-javaslatok előkészítése megszakadt.";
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("QuickOptimization.SqlAnalysis", ex);

            if (workspaceRevision != _workspaceRevision || connectionVersion != _databaseSession.Version) return;
            StatusMessage = version == _sqlVersion
                ? "Az SQL elemzése nem sikerült. A részleteket a napló tartalmazza."
                : "Az SQL közben megváltozott. Indítsd újra az elemzést.";
        }
        finally
        {
            if (_analysisCancellation == cancellation) _analysisCancellation = null;
            _isAnalyzing = false;
            RefreshAvailability();
        }
    }
}
