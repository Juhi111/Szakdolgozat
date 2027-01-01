using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using SqlPlanVisualizer.Core.Knowledge;
namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>A részletes példatár helyi cikkeit szűri, és a cikken belüli példaváltást kezeli.</summary>
public sealed partial class KnowledgeViewModel : ObservableObject
{
    public ObservableCollection<KnowledgeArticle> Articles { get; } = new();
    public string[] Categories { get; } = new[] { "Minden téma" }.Concat(KnowledgeCatalog.Articles.Select(a => a.Category).Distinct()).ToArray();
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _category = "Minden téma";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SampleNotice))]
    private KnowledgeArticle? _selectedArticle;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPrevious), nameof(CanNext), nameof(StepText), nameof(ExampleLabel))]
    private KnowledgeExample? _selectedExample;
    partial void OnSearchChanged(string value) => Filter();
    partial void OnCategoryChanged(string value) => Filter();
    partial void OnSelectedArticleChanged(KnowledgeArticle? value) => SelectedExample = value?.Examples.FirstOrDefault();
    public string SampleNotice => SelectedArticle?.Examples.Any(e => e.Visual is "plan" or "estimate") == true
        ? "Szemléltető, szerkesztett adatok • Nem valódi mérési eredmények • A váltás nem futtat SQL-t"
        : "PostgreSQL-lel ellenőrzött mintasorok • Nem a saját adatbázisod adatai • A váltás nem futtat SQL-t";
    public string ExampleLabel => SelectedExample?.Visual is "estimate" or "plan"
        ? "Szemléltető terv- vagy helyzetrészlet — nem futtatható SQL" : "SQL — kijelölhető és másolható";
    private int ExampleIndex => SelectedArticle is null || SelectedExample is null ? -1 : Array.IndexOf(SelectedArticle.Examples, SelectedExample);
    public bool CanPrevious => ExampleIndex > 0;
    public bool CanNext => ExampleIndex >= 0 && ExampleIndex < SelectedArticle!.Examples.Length - 1;
    public string StepText => SelectedArticle is null ? "" : $"{ExampleIndex + 1} / {SelectedArticle.Examples.Length} példa";
    public string ResultsText => Articles.Count == 0 ? "Nincs találat. Próbálj más keresést vagy kategóriát." : $"{Articles.Count} téma • {Articles.Sum(a => a.Examples.Length)} példa • offline is használható";
    /// <summary>Felépíti a helyi cikklistát, majd megnyitja a kért cikket vagy az első találatot.</summary>
    public KnowledgeViewModel(string? articleId = null)
    {
        Filter();
        if (articleId is not null)
            OpenArticle(articleId);
    }
    /// <summary>A kiválasztott cikken belül lépteti a szemléltető példát.</summary>
    public void Move(int direction)
    {
        if (SelectedArticle is null || ExampleIndex < 0)
            return;
        SelectedExample = SelectedArticle.Examples[Math.Clamp(ExampleIndex + direction, 0, SelectedArticle.Examples.Length - 1)];
    }
    /// <summary>Cikkazonosító alapján választ, előtte feloldva az azt esetleg elrejtő szűrőket.</summary>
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
    /// <summary>A helyi katalógust keresés és kategória szerint szűri, lehetőség szerint megtartva a kiválasztott cikket.</summary>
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
