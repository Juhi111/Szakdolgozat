using System.Collections.ObjectModel;
using System.Globalization;
using SqlPlanVisualizer.Core.Knowledge;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public sealed class SqlKnowledgeViewModel : ViewModelBase
{
    private readonly Stack<string> _navigation = new();
    private string _search = "", _category = "Minden téma";
    private SqlKnowledgeArticle? _selected;
    public ObservableCollection<SqlKnowledgeArticle> Articles { get; } = [];
    public string[] Categories { get; } = ["Minden téma", .. SqlKnowledgeCatalog.Categories];
    public string Search { get => _search; set { if (_search == value) return; _search = value; OnPropertyChanged(); Filter(); } }
    public string Category { get => _category; set { if (_category == value) return; _category = value; OnPropertyChanged(); Filter(); } }
    public SqlKnowledgeArticle? SelectedArticle
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value; OnPropertyChanged(); }
    }
    public bool CanGoBack => _navigation.Count > 0;
    public string ResultsText => Articles.Count == 0 ? "Nincs találat. Próbálj más keresést vagy témakört." : $"{Articles.Count} téma";
    public SqlKnowledgeViewModel() => Filter();
    public bool OpenRule(string? id) => SqlKnowledgeCatalog.ForRule(id) is { } article && OpenArticle(article.Id);
    public bool OpenArticle(string id)
    {
        if (SqlKnowledgeCatalog.Find(id) is not { } article) return false;
        if (SelectedArticle is { } current && current != article) _navigation.Push(current.Id);
        SelectWithoutFilter(article);
        OnPropertyChanged(nameof(CanGoBack));
        return true;
    }
    public void Back()
    {
        if (_navigation.TryPop(out var id) && SqlKnowledgeCatalog.Find(id) is { } article) SelectWithoutFilter(article);
        OnPropertyChanged(nameof(CanGoBack));
    }
    private void SelectWithoutFilter(SqlKnowledgeArticle article)
    {
        _search = ""; _category = "Minden téma";
        OnPropertyChanged(nameof(Search)); OnPropertyChanged(nameof(Category));
        Filter(); SelectedArticle = article;
    }
    private void Filter()
    {
        var selected = SelectedArticle;
        var matches = SqlKnowledgeCatalog.Search(Search).Where(a => Category == "Minden téma" || a.Category == Category)
            .OrderBy(a => Array.IndexOf(Categories, a.Category))
            .ThenBy(a => a.Title, StringComparer.Create(CultureInfo.GetCultureInfo("hu-HU"), false)).ToArray();
        Articles.Clear();
        foreach (var article in matches) Articles.Add(article);
        SelectedArticle = selected is not null && matches.Contains(selected) ? selected : matches.FirstOrDefault();
        OnPropertyChanged(nameof(ResultsText));
    }
}
