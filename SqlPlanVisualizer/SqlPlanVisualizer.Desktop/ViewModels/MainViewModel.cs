using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows.Input;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Core.Interfaces;

namespace SqlPlanVisualizer.Desktop.ViewModels
{
    /// <summary>
    /// A főablak adatait és parancsait kezeli:
    /// betölti az SQL-szöveget és a végrehajtási terveket,
    /// elindítja az SQL elemzését, és megjeleníti az eredményeket.
    /// </summary>
    public partial class MainViewModel : ViewModelBase
    {
        #region fields  

        private readonly DatabaseSession _databaseSession;
        private readonly IDatabaseExplainService _databaseExplainService;
        private bool _isFetchingExplain;
        private readonly IAnalysisHistoryRecorder _historyRecorder;
        private readonly IAnalysisWorkflowService _workflow;
        private readonly Func<IDatabaseExplainService, CombinedAnalysisResult, SqlRewriteComparisonService> _createComparison;

        private string? _analyzedSqlText;
        private string? _loadedExplainJson;
        private List<ExecutionPlan> _loadedPlans = new();
        private int _planDocumentVersion;

        private readonly IAnalysisSummaryWindowService _summaryWindowService;
        private SqlStatementSummary? _selectedSummaryStatement;
        private ExecutionPlan? _selectedSummaryPlan;
        private StatementPlanPair? _summaryPair;
        public bool CanAnalyze => CanChooseAnalysisMode && (AnalysisMode == 0 || SelectedSummaryStatement is not null);

        /// <summary>
        /// Az SQL-dokumentum verziója, amellyel kiszűrhetők
        /// a fájlcsere vagy felületürítés előtt indított elemzések eredményei.
        /// </summary>
        private int _sqlDocumentVersion;

        /// <summary>
        /// A megjelenített végrehajtási tervek gyökércsomópontjait tárolja.
        /// </summary>
        private List<PlanNode> _planRoots = new();

        // A megjelenített SQL-szöveg és állapotüzenet háttérmezői.
        private string sqlText = string.Empty;
        private string statusMessage = "Nincs betöltött fájl";

        /// <summary>
        /// Az SQL- és JSON-fájlok kiválasztására szolgáló ablakokat nyitja meg.
        /// </summary>
        private readonly IInputFileDialogService _fileDialogService;

        /// <summary>
        /// Aszinkron módon beolvassa a kiválasztott fájl szövegét.
        /// </summary>
        private readonly ITextFileReader _textFileReader;

        /// <summary>
        /// A végrehajtási terv fájában kijelölt csomópontot tárolja.
        /// </summary>
        private PlanNode? _selectedNode;
        private readonly SqlAnalysisService _analysisService;

        #endregion

        #region properties and commands
        // A felület parancsai: SQL-elemzés, SQL- és JSON-betöltés, valamint felületürítés.
        public ICommand AnalyzeCommand
        {
            get;
        }
        public ICommand OpenSqlCommand
        {
            get;
        }
        public ICommand OpenJsonCommand
        {
            get;
        }
        public ICommand DeleteContent
        {
            get;
        }
        public ICommand CreateSummaryCommand
        {
            get;
        }
        public ICommand FetchEstimatedPlanCommand
        {
            get;
        }
        public ICommand FetchActualPlanCommand
        {
            get;
        }

        public bool IsFetchingExplain
        {
            get => _isFetchingExplain;
            private set
            {
                if (_isFetchingExplain == value)
                    return;
                _isFetchingExplain = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanFetchExplain));
                OnPropertyChanged(nameof(CanChooseAnalysisMode));
                OnPropertyChanged(nameof(CanAnalyze));
                OnPropertyChanged(nameof(InputGuidance));
                OnPropertyChanged(nameof(CanCreateSummary));
            }
        }

        public bool CanFetchExplain => IsOnline && !IsFetchingExplain && !IsAnalyzing;


        /// <summary>
        /// Az Üzenetek fülön megjelenített, időbélyeggel ellátott naplóbejegyzések.
        /// </summary>
        public ObservableCollection<string> Messages { get; } = new ObservableCollection<string>();

        /// <summary>
        /// Az összegzéshez kiválasztható, feldolgozott SELECT utasítások.
        /// </summary>
        public ObservableCollection<SqlStatementSummary> StatementsForSummary { get; } = new();

        /// <summary>
        /// Az összegzéshez kiválasztható végrehajtási tervek.
        /// </summary>
        public ObservableCollection<ExecutionPlan> PlansForSummary { get; } = new();

        /// <summary>
        /// A Javaslatok fülön megjelenített elemzési találatok.
        /// </summary>
        public ObservableCollection<SqlAnalysisFinding> Suggestions { get; } = new();

        /// <summary>
        /// A végrehajtási tervek elemzéséből származó találatok.
        /// </summary>
        public ObservableCollection<PlanAnalysisFinding> PlanSuggestions { get; } = new();

        /// <summary>
        /// A kijelölt tervcsomópont, amelynek adatai a részletező panelen jelennek meg.
        /// Változásáról értesíti a felületet.
        /// </summary>
        public PlanNode? SelectedNode
        {
            get
            {
                return _selectedNode;
            }
            set
            {
                if (value == _selectedNode)
                    return;
                _selectedNode = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// A betöltött SQL-szöveg. Változásáról értesíti a felületet.
        /// </summary>
        public string SqlText
        {
            get => sqlText;
            set
            {
                string normalizedText = (value ?? string.Empty).ReplaceLineEndings("\r\n");

                if (normalizedText == sqlText)
                    return;

                _sqlDocumentVersion++;
                sqlText = normalizedText;
                OnPropertyChanged();
                OnPropertyChanged(nameof(InputGuidance));
                _analyzedSqlText = null;
                _preparedResults.Clear();
                OnPropertyChanged(nameof(VisualizationResult));
                Suggestions.Clear();
                StatementsForSummary.Clear();
                SelectedSummaryStatement = null;
                ClearSummaryPair();
            }
        }

        /// <summary>
        /// Az állapotsor aktuális üzenete. Változásáról értesíti a felületet.
        /// </summary>
        public string StatusMessage
        {
            get
            {
                return statusMessage;
            }
            set
            {
                if (value == statusMessage)
                    return;
                statusMessage = value;
                OnPropertyChanged();
            }
        }

        /// <summary>
        /// A tervfában megjelenített gyökércsomópontok.
        /// A lista cseréjéről értesíti a felületet.
        /// </summary>
        public List<PlanNode> PlanRoots
        {
            get
            {
                return _planRoots;
            }
            set
            {
                if (value == _planRoots)
                    return;
                _planRoots = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(InputGuidance));
                OnPropertyChanged(nameof(VisualizationResult));
            }
        }

        #endregion

        #region constructors
        /// <summary>
        /// Létrehozza az elemző szolgáltatásokat és a főablak parancsait.
        /// </summary>
        public MainViewModel(AppSettings settings, DatabaseSession databaseSession, IDatabaseExplainService databaseExplainService)
            : this(databaseSession, databaseExplainService, MainViewModelDependencies.Create(settings)) { }

        public MainViewModel(DatabaseSession databaseSession, IDatabaseExplainService databaseExplainService, MainViewModelDependencies dependencies)
        {
            ArgumentNullException.ThrowIfNull(databaseSession);
            ArgumentNullException.ThrowIfNull(databaseExplainService);
            ArgumentNullException.ThrowIfNull(dependencies);
            _databaseSession = databaseSession;
            _databaseExplainService = DatabaseServiceBoundary.ForExplain(databaseExplainService);
            _workflow = dependencies.Workflow;
            _historyRecorder = dependencies.History;
            _textFileReader = dependencies.TextReader;
            _fileDialogService = dependencies.FileDialogs;
            _summaryWindowService = dependencies.SummaryWindows;
            _analysisService = dependencies.SqlAnalysis;
            _createComparison = dependencies.CreateComparison;

            PlansForSummary.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(ShowPlanSelector)); OnPropertyChanged(nameof(PlanSelectionText)); OnPropertyChanged(nameof(InputGuidance)); OnPropertyChanged(nameof(CanCreateSummary)); };
            OpenSqlCommand = new AsyncRelayCommand(OpenSqlAsync);
            OpenJsonCommand = new AsyncRelayCommand(OpenJsonAsync);
            AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync);
            DeleteContent = new AsyncRelayCommand(DeleteWindow);
            CreateSummaryCommand = new AsyncRelayCommand(() => CreateSummaryAsync());
            FetchEstimatedPlanCommand = new AsyncRelayCommand(() => FetchPlanAsync(false));
            FetchActualPlanCommand = new AsyncRelayCommand(() => FetchPlanAsync(true));
        }
        #endregion

        #region methods

        /// <summary>
        /// Az összegzéshez kiválasztott SQL-utasítás.
        /// </summary>
        public SqlStatementSummary? SelectedSummaryStatement
        {
            get => _selectedSummaryStatement;
            set
            {
                if (_selectedSummaryStatement == value)
                    return;

                _selectedSummaryStatement = value;
                OnPropertyChanged();
                SelectPlanForStatement();
                ClearSummaryPair();
                TryAutoPair();
                OnPropertyChanged(nameof(CanAnalyze));
                OnPropertyChanged(nameof(InputGuidance));
                OnPropertyChanged(nameof(CanCreateSummary));
            }
        }

        /// <summary>
        /// Az összegzéshez kiválasztott végrehajtási terv.
        /// </summary>
        public ExecutionPlan? SelectedSummaryPlan
        {
            get => _selectedSummaryPlan;
            set
            {
                if (_selectedSummaryPlan == value)
                    return;

                _selectedSummaryPlan = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectedPlanOriginText));
                OnPropertyChanged(nameof(ShowPlanSelector));
                OnPropertyChanged(nameof(PlanSelectionText));
                OnPropertyChanged(nameof(InputGuidance));
                OnPropertyChanged(nameof(CanCreateSummary));
                ClearSummaryPair();
                SelectOriginalStatement();
                OnPropertyChanged(nameof(VisualizationResult));
            }
        }

        /// <summary>
        /// A megerősített párosítás állapotát mutatja.
        /// </summary>
        public bool ShowPlanSelector => PlansForSummary.Count > 1 && PlansForSummary.Any(p => p.Origin?.Source != PlanSourceKind.Database);
        public string PlanSelectionText => SelectedSummaryPlan is { } plan
            ? $"{plan.PlanIndex}. terv – {plan.Root.NodeType}" : "Ehhez az utasításhoz még nincs kiválasztott terv.";

        private void SelectPlanForStatement()
        {
            if (SelectedSummaryStatement is not { } statement)
                return;
            var matching = PlansForSummary.Where(p => MatchesCurrentSource(statement, p)).ToArray();
            if (matching.Length == 1)
            {
                // Ne változtassuk vissza az SQL-kiválasztást a korábban lekért terv alapján.
                _selectedSummaryPlan = matching[0];
            }
            else if (SelectedSummaryPlan?.Origin?.Source == PlanSourceKind.Database)
                _selectedSummaryPlan = null;
            OnPropertyChanged(nameof(SelectedSummaryPlan));
            OnPropertyChanged(nameof(SelectedPlanOriginText));
            OnPropertyChanged(nameof(PlanSelectionText));
            OnPropertyChanged(nameof(InputGuidance));
            OnPropertyChanged(nameof(CanCreateSummary));
        }

        public string SelectedPlanOriginText => SelectedSummaryPlan?.Origin?.Description ?? "A terv eredete nem ismert.";
        public string PairingInstruction => string.IsNullOrWhiteSpace(SqlText) ? "SQL nélkül a kiválasztott terv önállóan elemezhető az Elemzés indítása gombbal; nincs szükség párosításra." : AnalysisMode is 1 or 2 ? "Az elemzés végén az összegzés automatikusan megnyílik; külön párosítás nem szükséges." : SelectedSummaryPlan?.Origin?.Source == PlanSourceKind.Database
            ? "Az adatbázisból lekért tervet csak az eredeti SQL-utasításával lehet összesíteni. A párosítás automatikus."
            : "Az összegzés készítésével megerősíted, hogy a kiválasztott terv a kiválasztott SQL-utasításhoz tartozik.";

        public string SummaryStatus => _summaryPair is not null
            ? $"{(_summaryPair.Plan.Origin?.Source == PlanSourceKind.Database ? "Automatikusan párosítva" : "Párosítva")}: {_summaryPair.Statement.StatementIndex}. SQL-utasítás és {_summaryPair.Plan.PlanIndex}. terv."
            : SelectedSummaryPlan?.Origin?.Source == PlanSourceKind.Database
                ? "A tervhez tartozó eredeti SQL nincs kiválasztva vagy megváltozott. Töltsd vissza és elemezd az eredeti dokumentumot, vagy kérj új tervet."
                : AnalysisMode is 1 or 2 ? "Válassz SQL-utasítást, majd indítsd el az elemzést." : "Válassz SQL-utasítást és tervet, majd erősítsd meg a párosítást.";

        private bool MatchesCurrentSource(SqlStatementSummary statement, ExecutionPlan plan) =>
            _analyzedSqlText == SqlText && StatementsForSummary.Contains(statement) && PlansForSummary.Contains(plan) &&
            PlanOriginMatcher.Matches(plan.Origin, SqlText, statement);

        private void SelectOriginalStatement()
        {
            if (SelectedSummaryPlan?.Origin?.Source == PlanSourceKind.Database)
            {
                SelectedSummaryStatement = StatementsForSummary.FirstOrDefault(statement => MatchesCurrentSource(statement, SelectedSummaryPlan));
                TryAutoPair();
            }
        }

        private void TryAutoPair()
        {
            if (SelectedSummaryStatement is { } statement && SelectedSummaryPlan is { } plan && MatchesCurrentSource(statement, plan))
                _summaryPair = new StatementPlanPair(statement, plan);
            OnPropertyChanged(nameof(SummaryStatus));
            OnPropertyChanged(nameof(PairingInstruction));
        }

        private void ClearSummaryPair()
        {
            _summaryPair = null;
            OnPropertyChanged(nameof(VisualizationResult));
            OnPropertyChanged(nameof(SummaryStatus));
            OnPropertyChanged(nameof(PairingInstruction));
        }

        /// <summary>
        /// Ellenőrzi a kiválasztást, és eltárolja az összetartozónak jelölt elemeket.
        /// </summary>
        private async Task CreateSummaryAsync(bool fromWorkflow = false)
        {
            if (IsAnalyzing && !fromWorkflow)
                return;
            if (SelectedSummaryStatement is null || SelectedSummaryPlan is null)
            {
                ReportMessage("Az összegzéshez válassz SQL-utasítást és végrehajtási tervet.");
                return;
            }

            if (!StatementsForSummary.Contains(SelectedSummaryStatement) ||
                !PlansForSummary.Contains(SelectedSummaryPlan))
            {
                ClearSummaryPair();
                ReportMessage("A kiválasztott elemek már nem tartoznak az aktuális elemzéshez.");
                return;
            }

            if (SelectedSummaryPlan.Origin?.Source == PlanSourceKind.Database && !MatchesCurrentSource(SelectedSummaryStatement, SelectedSummaryPlan))
            {
                ClearSummaryPair();
                ReportMessage("A lekért terv nem ehhez az SQL-utasításhoz tartozik. Elemezd az eredeti SQL-t, vagy kérj új tervet.");
                return;
            }

            if (fromWorkflow && SelectedSummaryPlan.Origin?.Source != PlanSourceKind.Database &&
                !ReferenceEquals(_summaryPair?.Plan, SelectedSummaryPlan))
            {
                if (!_summaryWindowService.ConfirmFilePair(SelectedSummaryStatement.StatementIndex, SelectedSummaryPlan.PlanIndex))
                {
                    ReportMessage("Válaszd ki az összetartozó SQL-t és tervet az SQL–terv párosítás fülön.");
                    return;
                }
            }
            _summaryPair = new StatementPlanPair(SelectedSummaryStatement, SelectedSummaryPlan);

            var result = _preparedResults.TryGetValue(SelectedSummaryPlan, out var prepared) && ReferenceEquals(prepared.Pair.Statement, SelectedSummaryStatement)
                ? prepared : _workflow.Combine(_summaryPair, Suggestions, PlanSuggestions);

            _preparedResults[SelectedSummaryPlan] = result;
            OnPropertyChanged(nameof(VisualizationResult));
            string? sqlSnapshot = _analyzedSqlText;
            string? jsonSnapshot = _loadedExplainJson;

            OnPropertyChanged(nameof(SummaryStatus));

            result.IsOffline = IsOffline;
            result.GeneralReviewRequested = Configuration.FeatureAvailability.GeneralDatabaseReview && !IsOffline && GeneralDatabaseReviewEnabled;
            result.GeneralReviewSchema = GeneralReviewSchema;
            RememberSummary(() => _summaryWindowService.Show(result, sqlSnapshot, result.IsOffline ? null : _databaseSession, result.IsOffline ? null : _createComparison(_databaseExplainService, result), _analysisService));

            await SaveHistoryAsync(result, sqlSnapshot, jsonSnapshot);
        }

        /// <summary>
        /// Kiüríti a megjelenített SQL-t, terveket, javaslatokat és üzeneteket.
        /// A dokumentumverzió növelésével érvényteleníti a korábban indított elemzések eredményét.
        /// </summary>
        /// <returns>Egy már befejezett feladatot a parancs által elvárt visszatérési típushoz.</returns>
        private Task DeleteWindow()
        {
            _sqlDocumentVersion++;
            Suggestions.Clear();
            Messages.Clear();
            SelectedNode = null;
            StatusMessage = "Nincs betöltött fájl";
            PlanRoots = new List<PlanNode>();
            SqlText = string.Empty;
            StatementsForSummary.Clear();
            SelectedSummaryStatement = null;
            SelectedSummaryPlan = null;
            ClearSummaryPair();
            PlansForSummary.Clear();
            PlanSuggestions.Clear();
            _analyzedSqlText = null;
            _loadedExplainJson = null;
            _loadedPlans.Clear();
            _planDocumentVersion++;

            return Task.CompletedTask;
        }

        private Task? _sqlPreparationTask;
        private int _sqlPreparationVersion = -1;
        /// <summary>Előkészíti az utasításlistát és az SQL-találatokat, adatbázis-futtatás nélkül. A változatlan SQL eredményét újrahasználja.</summary>
        public Task PrepareSqlAsync()
        {
            if (_analyzedSqlText == SqlText)
                return Task.CompletedTask;
            if (_sqlPreparationVersion == _sqlDocumentVersion && _sqlPreparationTask is { IsCompleted: false })
                return _sqlPreparationTask;
            _sqlPreparationVersion = _sqlDocumentVersion;
            return _sqlPreparationTask = PrepareSqlCoreAsync();
        }

        private async Task PrepareSqlCoreAsync()
        {
            string sql = SqlText;
            if (_analyzedSqlText == sql)
                return;
            int version = _sqlDocumentVersion;
            int? selectedIndex = SelectedSummaryStatement?.StatementIndex;
            _analyzedSqlText = null;
            Suggestions.Clear();
            StatementsForSummary.Clear();
            SelectedSummaryStatement = null;
            _preparedResults.Clear();
            OnPropertyChanged(nameof(VisualizationResult));
            if (string.IsNullOrWhiteSpace(sql))
                return;
            try
            {
                var result = await _workflow.AnalyzeSqlAsync(sql);
                if (version != _sqlDocumentVersion)
                    return;
                if (!result.Summary.IsSuccess)
                {
                    ReportMessage($"Hiba az SQL feldolgozásakor: {result.Summary.ErrorMessage}");
                    return;
                }
                _analyzedSqlText = sql;
                foreach (var statement in result.Summary.Statements)
                    if (statement.StatementType == "SELECT")
                        StatementsForSummary.Add(statement);
                    else
                        ReportMessage($"A(z) {statement.StatementIndex}. utasítás kimaradt ({statement.StatementType}). Csak SELECT utasításokat elemzünk.");
                foreach (var finding in result.Findings)
                    Suggestions.Add(finding);
                SelectedSummaryStatement = StatementsForSummary.FirstOrDefault(s => s.StatementIndex == selectedIndex)
                    ?? (StatementsForSummary.Count == 1 ? StatementsForSummary[0] : null);
                ReportMessage($"SQL-elemzés elkészült. Utasítások: {StatementsForSummary.Count}. Találatok: {Suggestions.Count}.");
            }
            catch (Exception ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                if (version == _sqlDocumentVersion)
                    ReportMessage($"Az SQL elemzése nem sikerült: {ex.Message}");
            }
        }

        private async Task AnalyzeLoadedAsync()
        {
            await PrepareSqlAsync();
            var plans = _loadedPlans.ToArray();
            int planVersion = _planDocumentVersion;
            var previousPlan = SelectedSummaryPlan;
            PlanSuggestions.Clear();
            PlansForSummary.Clear();
            SelectedSummaryPlan = null;
            if (plans.Length == 0)
                return;
            var findings = await _workflow.AnalyzePlansAsync(plans);
            if (planVersion != _planDocumentVersion)
                return;
            foreach (var plan in plans)
                PlansForSummary.Add(plan);
            foreach (var finding in findings)
                PlanSuggestions.Add(finding);
            var selectedStatement = SelectedSummaryStatement;
            var planToSelect = previousPlan is not null && PlansForSummary.Contains(previousPlan) ? previousPlan
                : PlansForSummary.Count == 1 ? PlansForSummary[0] : null;
            if (planToSelect?.Origin?.Source == PlanSourceKind.Database)
                planToSelect = selectedStatement is null ? null : PlansForSummary.FirstOrDefault(p => MatchesCurrentSource(selectedStatement, p));
            SelectedSummaryPlan = planToSelect;
            SelectPlanForStatement();
            TryAutoPair();
            OnPropertyChanged(nameof(VisualizationResult));
            ReportMessage($"Tervelemzés elkészült. Tervek: {plans.Length}. Találatok: {PlanSuggestions.Count}.");
        }

        /// <summary>
        /// SQL-fájlt választat ki, törli a korábbi SQL-t és javaslatokat, majd beolvassa az új szöveget.
        /// A betöltés eredményét és az esetleges fájlhozzáférési hibát az állapotsorban jelzi.
        /// </summary>
        /// <returns>A fájlbetöltés befejezését jelző feladat.</returns>
        private async Task OpenSqlAsync()
        {

            var path = _fileDialogService.SelectSqlFile();
            if (path is null)
                return;

            _sqlDocumentVersion++;
            SqlText = string.Empty;
            _analyzedSqlText = null;
            Suggestions.Clear();
            SelectedSummaryStatement = null;
            ClearSummaryPair();
            StatementsForSummary.Clear();

            try
            {
                StatusMessage = "SQL-fájl betöltése…";
                int version = _sqlDocumentVersion;
                string content = await _textFileReader.ReadAsync(path);
                if (version != _sqlDocumentVersion)
                    return;
                if (string.IsNullOrWhiteSpace(content))
                {
                    StatusMessage = "A kiválasztott SQL-fájl üres vagy csak üres karaktereket tartalmaz.";
                }
                else
                {
                    SqlText = content;
                    await PrepareSqlAsync();
                }

            }
            catch (UnauthorizedAccessException ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                StatusMessage = $"Nincs jogosultság a fájl olvasásához: {ex.Message}";
            }
            catch (IOException ex)
            {
                StatusMessage = $"Nem sikerült beolvasni a fájlt: {ex.Message}";
            }

        }

        /// <summary>
        /// Beolvassa a kiválasztott EXPLAIN JSON-fájlt, és megjeleníti a terveket.
        /// </summary>
        private async Task OpenJsonAsync()
        {
            if (!IsOffline || !CanChooseAnalysisMode)
            {
                ReportMessage("EXPLAIN JSON betöltéséhez válts Offline módra.");
                return;
            }
            var path = _fileDialogService.SelectJsonFile();

            if (path is null)
                return;

            try
            {
                StatusMessage = "JSON-fájl betöltése…";
                string content = await _textFileReader.ReadAsync(path);

                if (string.IsNullOrWhiteSpace(content))
                {
                    StatusMessage = "A kiválasztott JSON-fájl üres vagy csak üres karaktereket tartalmaz.";
                    return;
                }

                LoadExplainJson(content, Path.GetFileName(path), new PlanOrigin { Source = PlanSourceKind.JsonFile, FileName = Path.GetFileName(path), CapturedAt = DateTimeOffset.UtcNow });
            }
            catch (UnauthorizedAccessException ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                StatusMessage = $"Nincs jogosultság a fájl olvasásához: {ex.Message}";
            }
            catch (IOException ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                StatusMessage = $"Nem sikerült beolvasni a fájlt: {ex.Message}";
            }
            catch (JsonException ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                StatusMessage = $"Nem sikerült feldolgozni az EXPLAIN JSON-t: {ex.Message}";
            }
        }

        /// <summary>
        /// Frissíti az állapotsort, és időbélyeggel hozzáadja az üzenetet a naplóhoz.
        /// </summary>
        /// <param name="message">A megjelenítendő és naplózandó üzenet.</param>
        private void ReportMessage(string message)
        {
            StatusMessage = message;
            Messages.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
        }

        private async Task SaveHistoryAsync(CombinedAnalysisResult result, string? sqlText, string? explainJson)
        {
            try
            {
                if (await _historyRecorder.SaveAsync(result, sqlText, explainJson))
                    ReportMessage("Az elemzési összegzés bekerült az előzményekbe.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                ReportMessage($"Az összegzés elkészült, de az előzmény mentése nem sikerült: {ex.Message}");
            }
        }

        /// <summary>
        /// Betölti az EXPLAIN JSON terveit, és törli a korábbi tervelemzés eredményeit.
        /// Az elemzést nem indítja el.
        /// </summary>
        private void LoadExplainJson(string json, string sourceName, PlanOrigin? origin = null)
        {
            var plans = _workflow.ParsePlans(json, origin);
            var roots = plans.Select(plan => plan.Root).ToList();

            _loadedExplainJson = json;
            _loadedPlans = plans;
            _planDocumentVersion++;

            SelectedSummaryPlan = null;
            ClearSummaryPair();
            PlansForSummary.Clear();
            PlanSuggestions.Clear();

            SelectedNode = null;
            PlanRoots = roots;

            ReportMessage($"Betöltve: {sourceName} ({plans.Count} terv). A vizsgálathoz indítsd el az Elemzést.");
        }

        /// <summary>
        /// Kiválasztja a tervlekéréshez használandó SQL-utasítást.
        /// </summary>
        private (string Sql, int StatementIndex) GetSqlForExplain()
        {
            if (string.IsNullOrWhiteSpace(SqlText))
                throw new InvalidOperationException("Először tölts be egy SQL-fájlt.");

            var summary = _workflow.ParseSql(SqlText);

            if (!summary.IsSuccess)
                throw new InvalidOperationException($"Az SQL nem dolgozható fel: {summary.ErrorMessage}");

            var selected = summary.Statements.Count == 1 ? summary.Statements[0] : SelectedSummaryStatement;

            if (selected is null || (summary.Statements.Count != 1 && (_analyzedSqlText != SqlText || !StatementsForSummary.Contains(selected))))
            {
                throw new InvalidOperationException(
                    "A fájl több utasítást tartalmaz. Az Összegzés fülön válaszd ki a lekérdezendő SQL-utasítást.");
            }

            if (selected.TextStart is not int start || start < 0 || start > SqlText.Length ||
                selected.TextLength <= 0 || selected.TextLength > SqlText.Length - start)
            {
                throw new InvalidOperationException("A kiválasztott SQL-utasítás szöveghatárai érvénytelenek. Elemezd újra a fájlt.");
            }

            return (SqlText.Substring(start, selected.TextLength), selected.StatementIndex);
        }

        /// <summary>
        /// Becsült vagy mért végrehajtási tervet kér le, majd elemzés nélkül betölti.
        /// </summary>
        private async Task<bool> FetchPlanAsync(bool analyze, bool fromWorkflow = false)
        {
            if (IsOffline)
            {
                ReportMessage("Offline módban nincs adatbázis-lekérés. Tölts be EXPLAIN JSON-fájlt.");
                return false;
            }
            if (IsAnalyzing && !fromWorkflow)
                return false;
            if (_isFetchingExplain)
                return false;

            if (!_databaseSession.HasConfiguration)
            {
                ReportMessage("Először válassz adatbázis-kapcsolatot, és kattints a Kapcsolat használata gombra.");
                return false;
            }

            IsFetchingExplain = true;

            int sqlVersion = _sqlDocumentVersion;
            int planVersion = _planDocumentVersion;
            string sqlSnapshot = SqlText;

            try
            {
                var request = GetSqlForExplain();
                string sql = request.Sql;
                var connection = _databaseSession.GetConnectionDetails();
                var origin = new PlanOrigin
                {
                    Source = PlanSourceKind.Database,
                    Mode = analyze ? PlanCaptureMode.Actual : PlanCaptureMode.Estimated,
                    CapturedAt = DateTimeOffset.UtcNow,
                    SqlText = sql,
                    DocumentHash = PlanOriginMatcher.HashDocument(sqlSnapshot),
                    StatementIndex = request.StatementIndex,
                    Host = connection.Options.Host,
                    Port = connection.Options.Port,
                    Database = connection.Options.Database,
                    Schema = connection.Options.Schema,
                    Username = connection.Options.Username
                };

                ReportMessage(analyze
                    ? "SQL végrehajtása és mért terv lekérése…"
                    : "Becsült végrehajtási terv lekérése…");

                string json = analyze
                    ? await _databaseExplainService.GetActualPlanAsync(connection.Options, connection.Password, sql, _workflowCancellation?.Token ?? default)
                    : await _databaseExplainService.GetEstimatedPlanAsync(connection.Options, connection.Password, sql, _workflowCancellation?.Token ?? default);

                if (sqlVersion != _sqlDocumentVersion || planVersion != _planDocumentVersion || sqlSnapshot != SqlText)
                {
                    ReportMessage("A tervlekérés közben megváltozott a betöltött SQL vagy terv. A visszakapott tervet nem töltöttük be.");
                    return false;
                }

                string planType = analyze ? "mért terv" : "becsült terv";
                LoadExplainJson(json, $"adatbázis: {connection.Options.Database} – {planType}", origin);
                return true;
            }
            catch (DatabaseOperationException ex)
            {
                DiagnosticLog.Default.Write("PlanFetch", ex);
                ReportMessage(ex.Message);
            }
            catch (ArgumentException ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                ReportMessage(ex.Message);
            }
            catch (FormatException ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                ReportMessage($"Az SQL formátuma hibás: {ex.Message}");
            }
            catch (InvalidOperationException ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                ReportMessage(ex.Message);
            }
            catch (JsonException ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                ReportMessage("Az adatbázis válaszát nem sikerült végrehajtási tervként feldolgozni.");
            }
            catch (OperationCanceledException)
            {
                ReportMessage("A tervlekérés megszakadt.");
            }
            catch (Exception ex)
            {
                DiagnosticLog.Default.Write("MainViewModel", ex);
                ReportMessage("Nem sikerült lekérni a tervet. Ellenőrizd a kapcsolatot, az SQL-ben szereplő objektumokat és a jogosultságokat. Időtúllépés is történhetett.");
            }
            finally
            {
                IsFetchingExplain = false;
            }
            return false;
        }
    }
}

#endregion
