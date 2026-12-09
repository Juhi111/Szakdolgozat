using System.Windows.Input;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private IDatabaseExplainService _explainService = null!;
    private CancellationTokenSource? _planCancellation;
    private CombinedAnalysisResult? _currentAnalysis, _currentSuggested;
    private SqlRewriteComparison? _currentComparison;
    private string? _currentSql;
    private string _analysisSource = "live";
    private bool _currentIsSqlOnly;
    private Func<Task>? _recordCurrent;
    private Action? _cancelOffline;
    public QueryPlansViewModel Plans { get; } = new();
    public DiagnosticsViewModel Diagnostics { get; } = new();
    private bool _fetchActualPlan;
    public bool FetchActualPlan
    {
        get => _fetchActualPlan;
        set { if (_fetchActualPlan == value) return; _fetchActualPlan = value; OnPropertyChanged(); OnPropertyChanged(nameof(EstimatedOnly)); }
    }
    public bool EstimatedOnly { get => !FetchActualPlan; set => FetchActualPlan = !value; }
    public bool IsFetchingPlan => _planCancellation is not null;
    public bool CanFetchPlan => CanRunSqlActions && _databaseSession.HasConfiguration && !string.IsNullOrWhiteSpace(SqlText);
    public ICommand FetchPlanCommand { get; private set; } = null!;
    public ICommand CancelPlanCommand { get; private set; } = null!;

    private void InitializePlanAnalysis(IDatabaseExplainService explainService)
    {
        _explainService = explainService;
        FetchPlanCommand = new AsyncRelayCommand(FetchPlanAsync);
        CancelPlanCommand = new AsyncRelayCommand(() => { CancelPlan(); return Task.CompletedTask; });
        Diagnostics.RuleRequested += OpenKnowledge;
        Diagnostics.NodeRequested += (result, node) => { if (Plans.FocusNode(result, node)) NavigationRequested?.Invoke("plans"); };
        RoutineBatch.ShowComparison = comparison => ViewComparison(comparison, "batch");
        RoutineBatch.OpenComparison = comparison => { ViewComparison(comparison, "batch"); SelectedTabIndex = 2; };
        RoutineBatch.RecordMeasurement = (_, _) => RecordCurrentAsync();
        RoutineBatch.InvalidateComparison = () => { if (_analysisSource == "batch") ClearLiveAnalysis(); };
    }

    private Task RecordCurrentAsync() => _recordCurrent?.Invoke() ?? Task.CompletedTask;
    public void CancelPlan() => _planCancellation?.Cancel();
    private void SuspendLivePublication()
    {
        _sqlVersion++;
        CancelPlan();
        CancelMeasurement();
        RoutineBatch.Cancel();
    }
    private void ClearLiveAnalysis()
    {
        CancelPlan();
        if (_analysisSource is "offline" or "history") return;
        Plans.ClearLive();
        Diagnostics.Clear();
        _currentAnalysis = _currentSuggested = null;
        _currentComparison = null;
        _currentSql = null;
        _currentLabel = null;
    }

    private void ShowSqlAnalysis(SqlDocumentAnalysis analysis, string sql, string source)
    {
        _currentLabel = null;
        _currentAnalysis = new(new(analysis.Summary.Statements[0], new ExecutionPlan(1, new PlanNode { NodeType = "SQL-elemzés" })), analysis.Findings, []);
        _currentSuggested = null;
        _currentComparison = null;
        _currentSql = sql;
        _currentIsSqlOnly = true;
        _analysisSource = source;
        Plans.Clear();
        Diagnostics.ShowSql(analysis);
    }

    public void ViewComparison(SqlRewriteComparison comparison, string source = "live")
    {
        _currentLabel = null;
        var original = _workflow.Combine(new(comparison.Original.Pair.Statement, comparison.ComparisonOriginalPlan), comparison.Original.SqlFindings, comparison.ComparisonOriginalFindings);
        if (comparison.Original.IndexAssessment is { } assessment) original.SetIndexAssessment(assessment);
        var suggested = _workflow.Combine(new(comparison.Original.Pair.Statement, comparison.SuggestedPlan), comparison.SqlFindings, comparison.PlanFindings);
        _currentComparison = comparison with { Original = original, MeasuredOriginalPlan = null, MeasuredOriginalFindings = null };
        _currentAnalysis = original;
        _currentSuggested = suggested;
        _currentSql = comparison.Suggestion.OriginalSql;
        _currentIsSqlOnly = false;
        _analysisSource = source == "live" && _routineContext is not null ? "routine" : source;
        Plans.ShowComparison(_currentComparison, original, suggested);
        Diagnostics.Show(original, suggested);
    }

    public Task FetchPlanAsync() => FetchPlanCoreAsync(false);

    private async Task FetchPlanCoreAsync(bool fromWorkflow)
    {
        RefreshConnectionStatus();
        if (!CanFetchPlan && !(fromWorkflow && WorkflowCanRun && !string.IsNullOrWhiteSpace(SqlText))) { StatusMessage = "Tervlekéréshez adj meg egy SELECT-et és válassz adatbázis-kapcsolatot."; return; }
        _cancelOffline?.Invoke();
        string sql = SqlText;
        int version = _sqlVersion, navigation = _navigationRevision;
        long connection = _databaseSession.Version;
        bool actual = fromWorkflow || FetchActualPlan;
        var (options, password) = _databaseSession.GetConnectionDetails();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(fromWorkflow ? _quickWorkflowCancellation!.Token : CancellationToken.None);
        _planCancellation = cancellation;
        var token = cancellation.Token;
        bool IsCurrent() => version == _sqlVersion && connection == _databaseSession.Version && !token.IsCancellationRequested;
        StatusMessage = actual ? "A SELECT futtatása és a mért terv lekérése…" : "A becsült terv lekérése…";
        RefreshAvailability();
        try
        {
            new ExplainQueryValidator().Validate(sql);
            var analysis = await _workflow.AnalyzeSqlAsync(sql, token);
            if (!analysis.Summary.IsSuccess || analysis.Summary.Statements.Count != 1) throw new InvalidOperationException("Egyetlen érvényes SELECT lekérdezést adj meg.");
            string json = actual ? await _explainService.GetActualPlanAsync(options, password, sql, token)
                : await _explainService.GetEstimatedPlanAsync(options, password, sql, token);
            var origin = new PlanOrigin { Source = PlanSourceKind.Database, Mode = actual ? PlanCaptureMode.Actual : PlanCaptureMode.Estimated, CapturedAt = DateTimeOffset.UtcNow,
                SqlText = sql, DocumentHash = PlanOriginMatcher.HashDocument(sql), StatementIndex = analysis.Summary.Statements[0].StatementIndex, Host = options.Host, Port = options.Port, Database = options.Database, Schema = options.Schema, Username = options.Username };
            var plans = _workflow.ParsePlans(json, origin);
            if (plans.Count != 1) throw new InvalidOperationException("A lekérés nem pontosan egy tervet adott vissza.");
            var findings = await _workflow.AnalyzePlansAsync(plans, token);
            var result = _workflow.Combine(new(analysis.Summary.Statements[0], plans[0]), analysis.Findings, findings);
            await _workflow.EnrichAsync(result, options, password, token);
            if (!IsCurrent()) return;
            _currentAnalysis = result; _currentSuggested = null; _currentComparison = null;
            _currentSql = sql; _currentIsSqlOnly = false; _analysisSource = "live"; _currentLabel = null;
            Plans.ShowAnalysis(result); Diagnostics.Show(result);
            StatusMessage = actual ? "A mért végrehajtási terv elkészült." : "A becsült végrehajtási terv elkészült. A SELECT nem futott le.";
            if (!fromWorkflow && navigation == _navigationRevision) NavigationRequested?.Invoke("plans");
            await RecordCurrentAsync();
        }
        catch (OperationCanceledException) { if (version == _sqlVersion && connection == _databaseSession.Version) StatusMessage = "A tervlekérés megszakadt."; }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("QuickOptimization.Plan", ex);
            if (IsCurrent()) StatusMessage = ex is FormatException or ArgumentException or InvalidOperationException ? ex.Message : "A tervlekérés nem sikerült. Ellenőrizd a kapcsolatot és a lekérdezést; a részleteket a napló tartalmazza.";
        }
        finally { _planCancellation = null; RefreshAvailability(); }
    }
}
