using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using SqlPlanVisualizer.Core.Knowledge;
namespace SqlPlanVisualizer.Desktop.ViewModels;

public sealed class KnowledgeViewModel : ObservableObject
{
    public ObservableCollection<KnowledgeArticle> Articles { get; } = new();
    public string[] Categories { get; } = new[] { "Minden téma" }.Concat(KnowledgeCatalog.Articles.Select(a => a.Category).Distinct()).ToArray();
    private string _search = "";
    public string Search
    {
        get => _search; set
        {
            if (_search == value)
                return;
            _search = value;
            OnPropertyChanged();
            Filter();
        }
    }
    private string _category = "Minden téma";
    public string Category
    {
        get => _category; set
        {
            if (_category == value)
                return;
            _category = value;
            OnPropertyChanged();
            Filter();
        }
    }
    private KnowledgeArticle? _selected;
    public KnowledgeArticle? SelectedArticle
    {
        get => _selected;
        set
        {
            if (_selected == value)
                return;
            _selected = value;
            OnPropertyChanged();
            SelectedExample = value?.Examples.FirstOrDefault();
        }
    }
    private KnowledgeExample? _example;
    public KnowledgeExample? SelectedExample
    {
        get => _example;
        set
        {
            if (_example == value)
                return;
            _example = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanPrevious));
            OnPropertyChanged(nameof(CanNext));
            OnPropertyChanged(nameof(StepText));
        }
    }
    private int ExampleIndex => SelectedArticle is null || SelectedExample is null ? -1 : Array.IndexOf(SelectedArticle.Examples, SelectedExample);
    public bool CanPrevious => ExampleIndex > 0;
    public bool CanNext => ExampleIndex >= 0 && ExampleIndex < SelectedArticle!.Examples.Length - 1;
    public string StepText => SelectedArticle is null ? "" : $"{ExampleIndex + 1} / {SelectedArticle.Examples.Length} példa";
    public string ResultsText => Articles.Count == 0 ? "Nincs találat. Próbálj más keresést vagy kategóriát." : $"{Articles.Count} téma • {Articles.Sum(a => a.Examples.Length)} példa • offline is használható";
    public KnowledgeViewModel(string? articleId = null)
    {
        Filter();
        if (articleId is not null)
            OpenArticle(articleId);
    }
    public void Move(int direction)
    {
        if (SelectedArticle is null || ExampleIndex < 0)
            return;
        SelectedExample = SelectedArticle.Examples[Math.Clamp(ExampleIndex + direction, 0, SelectedArticle.Examples.Length - 1)];
    }
    public bool OpenArticle(string id)
    {
        var article = KnowledgeCatalog.Find(id);
        if (article is null)
            return false;
        Search = "";
        Category = "Minden téma";
        SelectedArticle = article;
        return true;
    }
    private void Filter()
    {
        var selected = SelectedArticle;
        var matches = KnowledgeCatalog.Search(Search).Where(a => Category == "Minden téma" || a.Category == Category).ToArray();
        Articles.Clear();
        foreach (var article in matches)
            Articles.Add(article);
        SelectedArticle = selected is not null && matches.Contains(selected) ? selected : matches.FirstOrDefault();
        OnPropertyChanged(nameof(ResultsText));
    }
}
