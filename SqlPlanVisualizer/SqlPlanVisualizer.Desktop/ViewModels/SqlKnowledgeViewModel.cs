using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Analysis;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>A beágyazott tudástár keresése, szabálybesorolási szűrése és cikkek közötti navigációja.</summary>
public sealed class SqlKnowledgeViewModel : ObservableObject
{
    private readonly Stack<string> _navigation = new();
    public const string AllFamilies = "Minden szabálycsoport";
    public const string AllApplications = "Minden alkalmazási mód";
    private string _search = "", _category = "Minden téma", _ruleFamily = AllFamilies, _ruleApplication = AllApplications;
    private bool _offlineRewritesOnly;
    private SqlKnowledgeArticle? _selected;
    public ObservableCollection<SqlKnowledgeArticle> Articles { get; } = [];
    public string[] Categories { get; } = ["Minden téma", .. SqlKnowledgeCatalog.Categories];
    public string[] RuleFamilies { get; } = [AllFamilies, .. Enum.GetValues<SqlPlanVisualizer.Core.Analysis.RuleFamily>().Select(RuleCatalog.FamilyName)];
    public string[] RuleApplications { get; } = [AllApplications, .. Enum.GetValues<SqlPlanVisualizer.Core.Analysis.RuleApplication>().Select(RuleCatalog.ApplicationName)];
    public string RuleFamily
    {
        get => _ruleFamily;
        set
        {
            if (_ruleFamily == value || !RuleFamilies.Contains(value)) return;
            _ruleFamily = value;
            OnPropertyChanged();
            Filter();
        }
    }
    public string RuleApplication
    {
        get => _ruleApplication;
        set
        {
            if (_ruleApplication == value || !RuleApplications.Contains(value)) return;
            _ruleApplication = value;
            OnPropertyChanged();
            Filter();
        }
    }
    public bool OfflineRewritesOnly
    {
        get => _offlineRewritesOnly;
        set
        {
            if (_offlineRewritesOnly == value) return;
            _offlineRewritesOnly = value;
            OnPropertyChanged();
            Filter();
        }
    }

    public string Search
    {
        get => _search;
        set
        {
            if (_search == value) return;
            _search = value;
            OnPropertyChanged();
            Filter();
        }
    }
    public string Category
    {
        get => _category;
        set
        {
            if (_category == value) return;
            _category = value;
            OnPropertyChanged();
            Filter();
        }
    }
    public SqlKnowledgeArticle? SelectedArticle
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }
    public bool CanGoBack => _navigation.Count > 0;
    public string ResultsText => Articles.Count == 0 ? "Nincs találat. Próbálj más keresést vagy témakört." : $"{Articles.Count} téma";
    public SqlKnowledgeViewModel() => Filter();
    public bool OpenRule(string? id) => SqlKnowledgeCatalog.ForRule(id) is { } article && OpenArticle(article.Id);
    /// <summary>Azonosító alapján nyit cikket, és eltárolja a korábbi cikket a visszalépéshez.</summary>
    public bool OpenArticle(string id)
    {
        if (SqlKnowledgeCatalog.Find(id) is not { } article) return false;
        if (SelectedArticle is { } current && current != article) _navigation.Push(current.Id);
        SelectWithoutFilter(article);
        OnPropertyChanged(nameof(CanGoBack));
        return true;
    }
    /// <summary>A tudástáron belüli előző cikkre lép vissza.</summary>
    public void Back()
    {
        if (_navigation.TryPop(out var id) && SqlKnowledgeCatalog.Find(id) is { } article) SelectWithoutFilter(article);
        OnPropertyChanged(nameof(CanGoBack));
    }
    /// <summary>Hivatkozás követésekor feloldja a szűrőket, hogy a célcikk biztosan látható legyen.</summary>
    private void SelectWithoutFilter(SqlKnowledgeArticle article)
    {
        _search = "";
        _category = "Minden téma";
        _ruleFamily = AllFamilies;
        _ruleApplication = AllApplications;
        _offlineRewritesOnly = false;
        OnPropertyChanged(nameof(Search));
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(RuleFamily));
        OnPropertyChanged(nameof(RuleApplication));
        OnPropertyChanged(nameof(OfflineRewritesOnly));
        Filter();
        SelectedArticle = article;
    }
    /// <summary>A cikkhez kapcsolt szabályok besorolásán ellenőrzi a kiválasztott csoportot és alkalmazási módot.</summary>
    private bool MatchesRuleFilters(SqlKnowledgeArticle article)
    {
        if (RuleFamily == AllFamilies && RuleApplication == AllApplications && !OfflineRewritesOnly)
            return true;

        return article.RuleClassifications.Any(rule =>
            (RuleFamily == AllFamilies || rule.FamilyName == RuleFamily) &&
            (RuleApplication == AllApplications || rule.ApplicationName == RuleApplication) &&
            (!OfflineRewritesOnly || rule.CanSuggestOffline));
    }

    /// <summary>Keresési és szabályszűrés után témakör, majd magyar cím szerinti sorrendben frissíti a cikklistát.</summary>
    private void Filter()
    {
        var selected = SelectedArticle;
        var matches = SqlKnowledgeCatalog.Search(Search).Where(a => Category == "Minden téma" || a.Category == Category)
            .Where(MatchesRuleFilters)
            .OrderBy(a => Array.IndexOf(Categories, a.Category))
            .ThenBy(a => a.Title, StringComparer.Create(CultureInfo.GetCultureInfo("hu-HU"), false)).ToArray();
        Articles.Clear();
        foreach (var article in matches) Articles.Add(article);
        SelectedArticle = selected is not null && matches.Contains(selected) ? selected : matches.FirstOrDefault();
        OnPropertyChanged(nameof(ResultsText));
    }
}
