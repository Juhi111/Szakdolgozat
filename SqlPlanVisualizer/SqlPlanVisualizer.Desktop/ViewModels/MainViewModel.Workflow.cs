using SqlPlanVisualizer.Infrastructure.Diagnostics;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Commands;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class MainViewModel
{
    private Action? _reopenLastSummary;
    public bool GeneralDatabaseReviewEnabled
    {
        get; set;
    }
    public string GeneralReviewSchema { get; set; } = "";
    public bool CanReopenSummary => _reopenLastSummary is not null;
    public ICommand ReopenSummaryCommand => new AsyncRelayCommand(() => { _reopenLastSummary?.Invoke(); return Task.CompletedTask; });
    private void RememberSummary(Action open)
    {
        _reopenLastSummary = open;
        OnPropertyChanged(nameof(CanReopenSummary));
        open();
    }
    private readonly Dictionary<ExecutionPlan, CombinedAnalysisResult> _preparedResults = new();
    private CancellationTokenSource? _workflowCancellation;
    private bool _isAnalyzing;
    private int _analysisMode = 2;
    private bool _estimatedOnly;
    public int MainPanelIndex
    {
        get; set;
    }
    public bool IsOffline
    {
        get => AnalysisMode == 0; set
        {
            if (value != IsOffline)
                AnalysisMode = value ? 0 : (_estimatedOnly ? 1 : 2);
        }
    }
    public bool IsOnline
    {
        get => !IsOffline; set
        {
            if (value)
                IsOffline = false;
        }
    }
    public bool EstimatedOnly
    {
        get => _estimatedOnly; set
        {
            if (!CanChooseAnalysisMode)
                return;
            _estimatedOnly = value;
            if (IsOnline)
                AnalysisMode = value ? 1 : 2;
            OnPropertyChanged();
        }
    }
    public string WorkflowNotice => IsOffline ? "Offline elemzés: kizárólag a betöltött fájlokat vizsgáljuk. Nincs SQL-futtatás, adatbázis-lekérés vagy metaadat-vizsgálat."
        : EstimatedOnly ? "Csak becsült terv (EXPLAIN): a SELECT-et nem hajtjuk végre. Mért futásidő és tényleges sorszám nem készül."
        : "Adatbázisos elemzés (EXPLAIN ANALYZE): a kiválasztott SELECT ténylegesen lefut. Az alkalmazás lekéri és elemzi a mért tervet.";
    public string ConnectionStatus => !_databaseSession.HasConfiguration ? "Nincs beállított adatbázis-kapcsolat." : $"Kapcsolat: {_databaseSession.GetConnectionDetails().Options.Host}:{_databaseSession.GetConnectionDetails().Options.Port} / {_databaseSession.GetConnectionDetails().Options.Database}";
    public void RefreshConnectionStatus() => OnPropertyChanged(nameof(ConnectionStatus));
    public int AnalysisMode
    {
        get => _analysisMode;
        set
        {
            if (!CanChooseAnalysisMode || value is < 0 or > 2 || value == _analysisMode)
                return;
            bool switchingWorkflow = (_analysisMode == 0) != (value == 0);
            _analysisMode = value;
            if (value != 0)
                _estimatedOnly = value == 1;
            if (switchingWorkflow)
            {
                MainPanelIndex = 0;
                OnPropertyChanged(nameof(MainPanelIndex));
                _loadedPlans.Clear();
                _loadedExplainJson = null;
                _planDocumentVersion++;
                PlansForSummary.Clear();
                PlanRoots = new();
                PlanSuggestions.Clear();
                SelectedSummaryPlan = null;
                _preparedResults.Clear();
                ClearSummaryPair();
                _reopenLastSummary = null;
                OnPropertyChanged(nameof(CanReopenSummary));
                ReportMessage("Munkamód váltása: az SQL megmaradt; a korábbi mód tervét nem használjuk az új elemzéshez.");
            }
            foreach (string name in new[] { nameof(AnalysisMode), nameof(IsOffline), nameof(IsOnline), nameof(EstimatedOnly), nameof(WorkflowNotice), nameof(CanAnalyze), nameof(CanFetchExplain), nameof(ShowSummaryButton), nameof(PairingInstruction), nameof(SummaryStatus), nameof(InputGuidance), nameof(CanCreateSummary) })
                OnPropertyChanged(name);
        }
    }
    public bool IsAnalyzing
    {
        get => _isAnalyzing; private set
        {
            _isAnalyzing = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanChooseAnalysisMode));
            OnPropertyChanged(nameof(CanFetchExplain));
            OnPropertyChanged(nameof(CanAnalyze));
            OnPropertyChanged(nameof(CanCreateSummary));
        }
    }
    public bool ShowSummaryButton => AnalysisMode == 0;
    public bool CanChooseAnalysisMode => !IsAnalyzing && !IsFetchingExplain;
    public ICommand CancelAnalysisCommand => new AsyncRelayCommand(() => { _workflowCancellation?.Cancel(); return Task.CompletedTask; });

    public string InputGuidance => IsOnline ? "Tölts be SQL-t, válassz utasítást és adatbázis-kapcsolatot, majd indítsd az elemzést. A tervet automatikusan hozzárendeljük. A becsült terv az Elemzés → Elemzési beállítások menüben választható." : string.IsNullOrWhiteSpace(SqlText) && _loadedPlans.Count == 0
        ? "Tölts be SQL- vagy EXPLAIN JSON-fájlt az elemzés indításához."
        : AnalysisMode == 0 && _loadedPlans.Count == 0
        ? "Csak SQL van betöltve: a formai eredmények az SQL-megfigyelések fülön láthatók. Végrehajtási tervhez tölts be EXPLAIN JSON-fájlt. Adatbázis-lekéréshez válts Adatbázisos módra. SQL és terv együttes összegzése terv nélkül nem készíthető."
        : PairingInstruction;
    public bool CanCreateSummary => CanChooseAnalysisMode && SelectedSummaryStatement is not null && SelectedSummaryPlan is not null;
    private async Task AnalyzeAsync()
    {
        if (string.IsNullOrWhiteSpace(SqlText) && _loadedPlans.Count == 0)
        {
            ReportMessage("Tölts be SQL- vagy EXPLAIN JSON-fájlt az elemzéshez.");
            return;
        }
        if (AnalysisMode is 1 or 2 && !_databaseSession.HasConfiguration)
        {
            ReportMessage("Válassz adatbázis-kapcsolatot, majd kérd le a tervet.");
            return;
        }
        if (AnalysisMode is 1 or 2 && SelectedSummaryStatement is null)
        {
            ReportMessage("Válassz ki egy SQL-utasítást, majd indítsd el az Elemzést.");
            return;
        }
        if (IsAnalyzing || IsFetchingExplain)
            return;
        IsAnalyzing = true;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        _workflowCancellation = cancellation;
        _preparedResults.Clear();
        try
        {
            await PrepareSqlAsync();
            if (AnalysisMode is 1 or 2 && _analyzedSqlText != SqlText)
                return;
            if (AnalysisMode is 1 or 2 && !await FetchPlanAsync(AnalysisMode == 2, true))
                return;
            cancellation.Token.ThrowIfCancellationRequested();
            await AnalyzeLoadedAsync();
            if (!string.IsNullOrWhiteSpace(SqlText) && _analyzedSqlText != SqlText)
                return;
            int sqlVersion = _sqlDocumentVersion, planVersion = _planDocumentVersion;
            foreach (var plan in PlansForSummary.ToArray())
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var statement = StatementsForSummary.FirstOrDefault(s => MatchesCurrentSource(s, plan));
                if (statement is null)
                    continue; // A fájlból betöltött terv adatbázisa nem igazolt.
                var result = _workflow.Combine(new(statement, plan), Suggestions, PlanSuggestions);
                if (!IsOffline && _databaseSession.HasConfiguration)
                {
                    StatusMessage = "Az adatbázis adataival pontosítjuk a javaslatokat…";
                    var connection = _databaseSession.GetConnectionDetails();
                    await _workflow.EnrichAsync(result, connection.Options, connection.Password, cancellation.Token);
                }
                if (sqlVersion != _sqlDocumentVersion || planVersion != _planDocumentVersion)
                    return;
                _preparedResults[plan] = result;
            }
            cancellation.Token.ThrowIfCancellationRequested();
            if (sqlVersion != _sqlDocumentVersion || planVersion != _planDocumentVersion)
                return;
            if (AnalysisMode is 1 or 2 && SelectedSummaryStatement is { } selectedStatement && SelectedSummaryPlan is { } selectedPlan && MatchesCurrentSource(selectedStatement, selectedPlan))
            {
                await CreateSummaryAsync(true);
            }
            else if (AnalysisMode == 0 && SelectedSummaryStatement is not null && SelectedSummaryPlan is not null)
            {
                await CreateSummaryAsync(true);
            }
            else if (AnalysisMode == 0 && StatementsForSummary.Count == 0 && SelectedSummaryPlan is { } standalonePlan)
            {
                var result = new SqlPlanVisualizer.Core.Models.CombinedAnalysisResult(new(new SqlPlanVisualizer.Core.Models.SqlStatementSummary { StatementIndex = 0, StatementType = "Nincs SQL" }, standalonePlan), Array.Empty<SqlPlanVisualizer.Core.Models.SqlAnalysisFinding>(), PlanSuggestions.Where(f => f.PlanIndex == standalonePlan.PlanIndex));
                result.IsOffline = IsOffline;
                result.GeneralReviewRequested = Configuration.FeatureAvailability.GeneralDatabaseReview && !IsOffline && GeneralDatabaseReviewEnabled;
                result.GeneralReviewSchema = GeneralReviewSchema;
                RememberSummary(() => _summaryWindowService.Show(result, session: result.IsOffline ? null : _databaseSession));
            }
            else if (PlansForSummary.Count == 0)
            {
                OnPropertyChanged(nameof(InputGuidance));
            }
            else
                ReportMessage(SelectedSummaryPlan?.Origin?.Source == PlanSourceKind.Database
                ? "Az elemzés elkészült. Az Összegzés készítése gombbal megnyithatod a javaslatokat."
                : "Az elemzés elkészült. Az Összegzés fülön ellenőrizd az SQL és a betöltött terv párosítását.");
        }
        catch (OperationCanceledException) { ReportMessage("Az elemzést megszakítottuk vagy lejárt az időkerete. Új összegzés nem készült."); }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("MainViewModel.Workflow", ex);
            ReportMessage("Az elemzés nem fejeződött be. Ellenőrizd a bemenetet és a kapcsolatot, majd próbáld újra.");
        }
        finally { _workflowCancellation = null; IsAnalyzing = false; }
    }

}
