using CommunityToolkit.Mvvm.ComponentModel;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Csak a megjelenítés állapotát tárolja. A tervváltás és a csomópontkijelölés nem futtat SQL-t.</summary>
public sealed partial class QueryPlansViewModel : ObservableObject
{
    public CombinedAnalysisResult? Original { get; private set; }
    public CombinedAnalysisResult? Suggested { get; private set; }
    public SqlRewriteComparison? Comparison { get; private set; }
    public bool IsHistory { get; private set; }
    public bool IsOfflineFile { get; private set; }
    public bool IsOffline => IsHistory || IsOfflineFile;
    public bool HasPlan => Original is not null;
    public bool HasComparison => Comparison is not null;
    public bool HasSinglePlan => HasPlan && !HasComparison;
    public PlanNode? SelectedNode { get; private set; }
    public CombinedAnalysisResult? SelectedResult { get; private set; }
    public event Action<CombinedAnalysisResult, PlanNode>? NodeFocusRequested;

    public void ShowAnalysis(CombinedAnalysisResult result) => Set(result, null, null, false, false);
    public void ShowOffline(CombinedAnalysisResult result) => Set(result, null, null, false, true);
    public void ShowComparison(SqlRewriteComparison comparison, CombinedAnalysisResult? original = null, CombinedAnalysisResult? suggested = null) =>
        Set(original ?? comparison.OriginalVisualization, suggested ?? comparison.SuggestedVisualization, comparison, false, false);
    public void ShowHistory(CombinedAnalysisResult original, SqlRewriteComparison? comparison = null, CombinedAnalysisResult? suggested = null) =>
        Set(original, suggested ?? comparison?.SuggestedVisualization, comparison, true, false);

    /// <summary>Elengedi a tervpárt és a kijelölést, valamint érvényteleníti a folyamatban lévő export nézetazonosságát.</summary>
    public void ClearLive() { if (!IsOffline) Clear(); }
    /// <summary>Elengedi a tervpárt és a kijelölést, valamint érvényteleníti a folyamatban lévő export nézetazonosságát.</summary>
    public void ClearOffline() { if (IsOfflineFile) Clear(); }
    /// <summary>Elengedi a tervpárt és a kijelölést, valamint érvényteleníti a folyamatban lévő export nézetazonosságát.</summary>
    public void Clear()
    {
        ResetJsonExport();
        Original = Suggested = SelectedResult = null;
        Comparison = null;
        SelectedNode = null;
        IsHistory = IsOfflineFile = false;
        Notify();
    }

    /// <summary>Csak a jelenleg látható tervhez tartozó csomópontot engedi kijelölni.</summary>
    public bool FocusNode(CombinedAnalysisResult result, PlanNode node)
    {
        var target = new[] { Original, Suggested }.FirstOrDefault(r => r is not null &&
            ReferenceEquals(r.Pair.Plan, result.Pair.Plan) &&
            r.Pair.Plan.Root.DescendantsAndSelf().Any(candidate => ReferenceEquals(candidate, node)));
        if (target is null) return false;
        SelectedResult = target;
        SelectedNode = node;
        OnPropertyChanged(nameof(SelectedResult));
        OnPropertyChanged(nameof(SelectedNode));
        NodeFocusRequested?.Invoke(target, node);
        return true;
    }

    /// <summary>Egy helyen cseréli le a tervnézet forrását és alaphelyzetbe állítja a kijelölést.</summary>
    private void Set(CombinedAnalysisResult original, CombinedAnalysisResult? suggested, SqlRewriteComparison? comparison, bool history, bool offlineFile)
    {
        ArgumentNullException.ThrowIfNull(original);
        ResetJsonExport();
        Original = original;
        Suggested = suggested;
        Comparison = comparison;
        IsHistory = history;
        IsOfflineFile = offlineFile;
        SelectedResult = null;
        SelectedNode = null;
        Notify();
    }

    /// <summary>Az összetartozó nézettulajdonságok változását egyszerre jelzi a WPF-kötéseknek.</summary>
    private void Notify()
    {
        foreach (var name in new[] { nameof(Original), nameof(Suggested), nameof(Comparison), nameof(IsHistory), nameof(IsOfflineFile), nameof(IsOffline), nameof(HasPlan), nameof(HasComparison), nameof(HasSinglePlan), nameof(SelectedResult), nameof(SelectedNode) })
            OnPropertyChanged(name);
        NotifyJsonExport();
    }
}
