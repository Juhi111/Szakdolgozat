using System.Windows.Input;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Commands;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Az aktuális elemzés megállapításait jeleníti meg, adatbázis-művelet nélkül.</summary>
public sealed class DiagnosticsViewModel : ViewModelBase
{
    private IReadOnlyList<DiagnosticFindingItem> _items = [];
    private string _categoryFilter = "Összes";
    private bool _hasAnalysis;
    public event Action<string>? RuleRequested;
    public event Action<CombinedAnalysisResult, PlanNode>? NodeRequested;
    public IReadOnlyList<DiagnosticFindingItem> Items => _items;
    public IReadOnlyList<string> Categories { get; } = ["Összes", "SQL", "Terv", "Összekapcsolt"];
    public IEnumerable<DiagnosticFindingItem> VisibleItems => CategoryFilter == "Összes" ? Items : Items.Where(item => item.Category == CategoryFilter);
    public bool HasFindings => Items.Count > 0;
    public string Summary => !_hasAnalysis ? "Még nincs elemzés. Elemezz egy SQL-t vagy tölts be egy végrehajtási tervet."
        : Items.Count == 0 ? "A jelenlegi szabályok nem jeleztek megállapítást. Ez önmagában nem bizonyít optimális lekérdezést."
        : $"{Items.Count} megállapítás: {Items.Count(i => i.Category == "SQL")} SQL, {Items.Count(i => i.Category == "Terv")} terv és {Items.Count(i => i.Category == "Összekapcsolt")} összekapcsolt megfigyelés.";
    public string CategoryFilter
    {
        get => _categoryFilter;
        set
        {
            if (!Categories.Contains(value) || value == _categoryFilter) return;
            _categoryFilter = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(VisibleItems));
        }
    }

    public void Show(CombinedAnalysisResult original, CombinedAnalysisResult? suggested = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        var items = BuildItems(original, "Eredeti").ToList();
        if (suggested is not null) items.AddRange(BuildItems(suggested, "Javasolt"));
        Publish(items, true);
    }

    public void ShowSql(SqlDocumentAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        Publish(analysis.Findings.Select(f => SqlItem(f, "SQL", null)).ToArray(), true);
    }

    public void Clear() => Publish([], false);

    private IEnumerable<DiagnosticFindingItem> BuildItems(CombinedAnalysisResult result, string variant)
    {
        foreach (var finding in result.SqlFindings) yield return SqlItem(finding, variant, result);
        foreach (var finding in result.PlanFindings)
            yield return Create("Terv", variant, finding.RuleId, finding.Title, finding.Brief, finding.Description, finding.Recommendation,
                $"{finding.PlanIndex}. terv · {finding.Node.NodeType}" + (finding.Node.RelationName is { } relation ? $" · {relation}" : ""),
                finding.Assessment, result, finding.Node);
        foreach (var finding in result.CombinedFindings)
            yield return Create("Összekapcsolt", variant, finding.RuleId, finding.Title, finding.Brief,
                $"{finding.Description}\n\nSQL: {finding.SqlObservation}\nTerv: {finding.PlanObservation}", finding.Recommendation,
                $"{result.Pair.Plan.PlanIndex}. terv · {finding.RelatedPlanFinding.Node.NodeType}", finding.Assessment, result, finding.RelatedPlanFinding.Node);
    }

    private DiagnosticFindingItem SqlItem(SqlAnalysisFinding finding, string variant, CombinedAnalysisResult? result) =>
        Create("SQL", variant, finding.RuleId, finding.Title, finding.Brief, finding.Description, finding.Recommendation,
            $"{finding.StatementIndex}. utasítás" + (finding.SourceOffset is { } offset ? $" · pozíció: {offset}" : ""), result?.GetSqlFindingAssessment(finding) ?? finding.Assessment, result, null);

    private DiagnosticFindingItem Create(string category, string variant, string ruleId, string title, string brief, string description,
        string recommendation, string location, FindingAssessment? assessment, CombinedAnalysisResult? result, PlanNode? node)
    {
        // A találat csomópontja csak a saját tervének részeként navigálható; azonos nevű művelet nem helyettesíti.
        if (node is not null && (result is null || !ContainsNode(result.Pair.Plan.Root, node))) node = null;
        DiagnosticFindingItem? item = null;
        item = new(category, variant, ruleId, title, brief, description, recommendation, location, assessment, result, node,
            () => { if (Items.Contains(item!) && !string.IsNullOrWhiteSpace(ruleId)) RuleRequested?.Invoke(ruleId); },
            () => { if (Items.Contains(item!) && result is not null && node is not null) NodeRequested?.Invoke(result, node); });
        return item;
    }

    private static bool ContainsNode(PlanNode root, PlanNode target) => ReferenceEquals(root, target) || root.Children.Any(child => ContainsNode(child, target));
    private void Publish(IReadOnlyList<DiagnosticFindingItem> items, bool hasAnalysis)
    {
        _items = items;
        _hasAnalysis = hasAnalysis;
        _categoryFilter = "Összes";
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(VisibleItems));
        OnPropertyChanged(nameof(HasFindings));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(CategoryFilter));
    }
}

public sealed class DiagnosticFindingItem
{
    public string Category { get; }
    public bool IsInformational => SqlPlanVisualizer.Core.Analysis.RuleCatalog.Find(RuleId)?.Category == SqlPlanVisualizer.Core.Analysis.RuleCategory.Information;
    public string Variant { get; }
    public string RuleId { get; }
    public string Title { get; }
    public string Brief { get; }
    public string Description { get; }
    public string Recommendation { get; }
    public string Location { get; }
    public string EvidenceDescription { get; }
    public bool HasEvidence => EvidenceDescription.Length > 0;
    public bool HasKnowledge => !string.IsNullOrWhiteSpace(RuleId);
    public CombinedAnalysisResult? Result { get; }
    public PlanNode? Node { get; }
    public bool HasNode => Node is not null;
    public ICommand OpenKnowledgeCommand { get; }
    public ICommand ShowNodeCommand { get; }
    internal DiagnosticFindingItem(string category, string variant, string ruleId, string title, string brief, string description,
        string recommendation, string location, FindingAssessment? assessment, CombinedAnalysisResult? result, PlanNode? node,
        Action openKnowledge, Action showNode)
    {
        Category = category; Variant = variant; RuleId = ruleId; Title = title; Brief = brief;
        Description = description; Recommendation = recommendation; Location = location; Result = result; Node = node;
        EvidenceDescription = assessment is null ? "" : string.Join("\n", assessment.Evidence.Select(e => e.Detail));
        OpenKnowledgeCommand = new AsyncRelayCommand(() => { openKnowledge(); return Task.CompletedTask; });
        ShowNodeCommand = new AsyncRelayCommand(() => { showNode(); return Task.CompletedTask; });
    }
}
