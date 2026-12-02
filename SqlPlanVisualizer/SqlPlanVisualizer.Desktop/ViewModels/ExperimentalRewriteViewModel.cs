using System.Windows.Input;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
namespace SqlPlanVisualizer.Desktop.ViewModels;

public sealed class ExperimentalOptionViewModel(ExperimentalRewriteService.Candidate candidate)
{
    public string Key => candidate.Key;
    public string Title => candidate.Title;
    public string AffectedSql => candidate.AffectedSql;
    public string Risk => candidate.Risk;
    public bool IsSelected
    {
        get; set;
    }
    public bool NeedsColumns => Key == "columns";
    public string Columns { get; set; } = "";
}
public sealed class ExperimentalRewriteViewModel : ViewModelBase
{
    private readonly string _original;
    private readonly SqlRewriteSuggestion? _automatic;
    private readonly Action<SqlRewriteSuggestion> _publish;
    private string _status = "A választásokból külön kísérleti változat készül. Az előnézet készítése nem futtat SQL-t.";
    public IReadOnlyList<ExperimentalOptionViewModel> Options
    {
        get;
    }
    public IReadOnlyList<SqlAnalysisFinding> AdviceOnly
    {
        get;
    }
    public bool HasOptions => Options.Count > 0;
    public string Availability => HasOptions ? $"{Options.Count} alkalmazható kísérleti módosítás. Csak a kiinduló SQL-ben megtalált, támogatott alakok szerepelnek. A megjelölt feltételek mindegyikét átírjuk." : "Ehhez az SQL-változathoz jelenleg nincs alkalmazható kísérleti átírás. A további megfigyelések kézi döntést vagy új átírási szabályt igényelhetnek.";
    public string Status
    {
        get => _status; private set
        {
            _status = value;
            OnPropertyChanged();
        }
    }
    public string Baseline => _automatic is null ? "Kiindulás: az eredeti SQL." : "Kiindulás: az automatikus javaslat. A már elvégzett módosításokat megtartjuk.";
    public ICommand CreateCommand
    {
        get;
    }
    public ExperimentalRewriteViewModel(string original, SqlRewriteSuggestion? automatic, Action<SqlRewriteSuggestion> publish, IReadOnlyList<SqlAnalysisFinding>? findings = null)
    {
        _original = original;
        _automatic = automatic;
        _publish = publish;
        Options = ExperimentalRewriteService.Discover(original, automatic).Select(c => new ExperimentalOptionViewModel(c)).ToArray();
        // Keep the remaining observations visible even when a category has only partially supported shapes.
        AdviceOnly = (findings ?? automatic?.RemainingFindings ?? Array.Empty<SqlAnalysisFinding>()).ToArray();
        CreateCommand = new AsyncRelayCommand(() => { Create(); return Task.CompletedTask; });
    }
    public void Create()
    {
        try
        {
            var selected = Options.Where(o => o.IsSelected).ToArray();
            if (selected.Length == 0)
            {
                Status = "Válassz legalább egy alkalmazható módosítást.";
                return;
            }
            var suggestion = ExperimentalRewriteService.Create(_original, _automatic, selected.Select(o => o.Key).ToArray(), selected.FirstOrDefault(o => o.NeedsColumns)?.Columns ?? "");
            _publish(suggestion);
            Status = "A kísérleti változat elkészült az alábbi javaslatok között. Ellenőrizd az SQL-t; a futtatást külön indíthatod.";
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException) { Status = ex.Message; }
    }
}
