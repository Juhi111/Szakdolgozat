using System.Windows.Input;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public sealed class ExperimentalRewriteViewModel : ViewModelBase
{
    private readonly string _original;
    private readonly SqlRewriteSuggestion? _automatic;
    private readonly Action<SqlRewriteSuggestion> _publish;
    private string _status = "A választásokból külön, kísérleti változat készül. Az eredeti és az automatikus SQL megmarad. A készítés nem futtat SQL-t.";
    public bool RemoveDistinct { get; set; }
    public bool RemoveCaseFunction { get; set; }
    public bool PrefixSearch { get; set; }
    public bool SelectColumns { get; set; }
    public string Columns { get; set; } = "";
    public string Status { get => _status; private set { _status = value; OnPropertyChanged(); } }
    public bool CanRemoveDistinct => Supports("distinct");
    public bool CanRemoveCaseFunction => Supports("case");
    public bool CanPrefixSearch => Supports("prefix");
    public bool CanSelectColumns => Supports("columns");
    private bool Supports(string choice)
    {
        try { ExperimentalRewriteService.Create(_original, _automatic, [choice], "id"); return true; }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException) { return false; }
    }
    public string DistinctReason => CanRemoveDistinct ? "" : "A kiinduló SQL legkülső SELECT-jében nincs elhagyható közönséges DISTINCT. Az automatikus átírás már eltávolíthatta; DISTINCT ON nem támogatott.";
    public string CaseReason => CanRemoveCaseFunction ? "" : "Nincs támogatott LOWER/UPPER alak egy egyszerű WHERE/ON összehasonlítás bal oldalán.";
    public string PrefixReason => CanPrefixSearch ? "" : "Nincs támogatott, kezdő %-os pozitív LIKE literál. ILIKE, NOT LIKE, ESCAPE és összetett alakok nem támogatottak.";
    public string ColumnsReason => CanSelectColumns ? "" : "A kiinduló SQL kimenete nem egyetlen * vagy tábla.* elem: például már konkrét oszloplistát tartalmaz.";
    public string Baseline => _automatic is null ? "Kiindulás: az eredeti SQL." : "Kiindulás: az automatikus javaslat. Az ott elvégzett módosításokat megtartjuk.";
    public ICommand CreateCommand { get; }
    public ExperimentalRewriteViewModel(string original, SqlRewriteSuggestion? automatic, Action<SqlRewriteSuggestion> publish)
    {
        _original = original; _automatic = automatic; _publish = publish;
        CreateCommand = new AsyncRelayCommand(() => { Create(); return Task.CompletedTask; });
    }
    public void Create()
    {
        try
        {
            var choices = new List<string>();
            if (RemoveDistinct) choices.Add("distinct");
            if (RemoveCaseFunction) choices.Add("case");
            if (PrefixSearch) choices.Add("prefix");
            if (SelectColumns) choices.Add("columns");
            var suggestion = ExperimentalRewriteService.Create(_original, _automatic, choices, Columns);
            _publish(suggestion);
            Status = "A kísérleti változat elkészült az alábbi javaslatok között. Ellenőrizd a változásokat; a Mérési eredmények fülön külön indíthatod a futtatást.";
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
        { Status = ex.Message; }
    }
}
