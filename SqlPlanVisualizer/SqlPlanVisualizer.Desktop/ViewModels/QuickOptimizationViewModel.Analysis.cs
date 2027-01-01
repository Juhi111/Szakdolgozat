using System.Windows.Input;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using CommunityToolkit.Mvvm.Input;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public partial class QuickOptimizationViewModel
{
    private ExecutionPlanAnalysisService _planAnalysis = null!;
    private CancellationTokenSource? _planCancellation;
    private readonly AnalysisWorkspace _analysis = new();
    public QueryPlansViewModel Plans { get; } = new();
    public DiagnosticsViewModel Diagnostics { get; } = new();
    public bool IsFetchingPlan => _planCancellation is not null;
    public bool CanFetchPlan => CanRunSqlActions && _databaseSession.HasConfiguration && !string.IsNullOrWhiteSpace(SqlText);
    public ICommand FetchPlanCommand { get; private set; } = null!;

    /// <summary>Beköti a tervlekérést és a megállapításokból indított tudástári/csomópont-navigációt.</summary>
    private void InitializePlanAnalysis(IDatabaseExplainService explainService)
    {
        _planAnalysis = new(_workflow, explainService);
        FetchPlanCommand = new AsyncRelayCommand(FetchPlanAsync);
        Diagnostics.RuleRequested += OpenKnowledge;
        Diagnostics.NodeRequested += (result, node) => { if (Plans.FocusNode(result, node)) NavigationRequested?.Invoke(Screen.Plans); };
    }

    private Task RecordCurrentAsync() => History.RecordAnalysisAsync(CaptureCurrent);
    /// <summary>Megszakítja az élő tervlekérést és a korábban mért rutintervek megnyitását is.</summary>
    public void CancelPlan()
    {
        _planCancellation?.Cancel();
        CancelRoutinePlans();
    }
    /// <summary>Új megjelenítési forrás előtt leállítja a régi munkát, és verzióváltással kizárja annak késői eredményeit.</summary>
    private void SuspendLivePublication()
    {
        _analysisCancellation?.Cancel();
        _sqlVersion++;
        CancelPlan();
        CancelMeasurement();
        RoutineBatch.Cancel();
    }
    /// <summary>Csak az élő elemzést üríti; az archív és offline nézet önálló állapot marad.</summary>
    private void ClearLiveAnalysis()
    {
        CancelPlan();
        if (_analysis.Source is AnalysisSource.Offline or AnalysisSource.History) return;
        Plans.ClearLive();
        Diagnostics.Clear();
        _analysis.Clear();
    }

    /// <summary>Terv nélküli SQL-elemzést rögzít; a helykitöltő terv nem tényleges EXPLAIN-eredmény.</summary>
    private void ShowSqlAnalysis(SqlDocumentAnalysis analysis, string sql, AnalysisSource source)
    {
        var result = new CombinedAnalysisResult(new(analysis.Summary.Statements[0], new ExecutionPlan(1, new PlanNode { NodeType = "SQL-elemzés" })), analysis.Findings, []);
        _analysis.Publish(result, sql, source, sqlOnly: true);
        Plans.Clear();
        Diagnostics.ShowSql(analysis);
    }

    /// <summary>Az eredeti és javasolt eredményt együtt adja át a munkaterületnek, a tervnézetnek és a megállapításoknak.</summary>
    public void ViewComparison(SqlRewriteComparison comparison, AnalysisSource source = AnalysisSource.Live)
    {
        ClearOfflineSuggestions();
        var (current, suggested) = _planAnalysis.CompleteComparison(comparison);
        _analysis.Publish(current.Original, comparison.Suggestion.OriginalSql, source, comparison: current, suggested: suggested);
        Plans.ShowComparison(current, current.Original, suggested);
        Diagnostics.Show(current.Original, suggested);
    }

    public Task FetchPlanAsync() => FetchPlanCoreAsync(false);

    /// <summary>Lefuttatja az eredeti SELECT tervlekérését, majd az aktuális kérés eredményét megjeleníti és opcionálisan archiválja.</summary>
    private async Task FetchPlanCoreAsync(bool fromWorkflow)
    {
        RefreshConnectionStatus();
        if (!CanFetchPlan && !(fromWorkflow && WorkflowCanRun && !string.IsNullOrWhiteSpace(SqlText))) { StatusMessage = "Tervlekéréshez adj meg egy SELECT-et és válassz adatbázis-kapcsolatot."; return; }
        CancelRoutinePlans();
        Offline.Cancel();
        string sql = SqlText;
        int version = _sqlVersion, navigation = _navigationRevision;
        long connection = _databaseSession.Version;
        var (options, password) = _databaseSession.GetConnectionDetails();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(fromWorkflow ? _quickWorkflowCancellation!.Token : CancellationToken.None);
        _planCancellation = cancellation;
        var token = cancellation.Token;
        bool IsCurrent() => version == _sqlVersion && connection == _databaseSession.Version && !token.IsCancellationRequested;
        StatusMessage = "A SELECT futtatása és a mért terv lekérése…";
        RefreshAvailability();
        try
        {
            var result = await _planAnalysis.FetchActualAsync(sql, options, password, token);
            if (!IsCurrent()) return;
            ClearOfflineSuggestions();
            _analysis.Publish(result, sql, AnalysisSource.Live);
            Plans.ShowAnalysis(result); Diagnostics.Show(result);
            StatusMessage = "A mért végrehajtási terv elkészült.";
            if (!fromWorkflow && navigation == _navigationRevision) NavigationRequested?.Invoke(Screen.Plans);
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
