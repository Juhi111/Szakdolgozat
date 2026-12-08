using System.Windows.Input;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public sealed class RoutineBrowserViewModel : ViewModelBase
{
    private readonly IRoutineCatalogService _service;
    private readonly DatabaseSession _session;
    private CancellationTokenSource? _operation;
    private long _connectionVersion;
    private string _name = "", _schema = "", _definition = "", _status = "Válassz kapcsolatot, majd keress név vagy névrészlet alapján. Üres névvel is kereshetsz.";
    private IReadOnlyList<DatabaseRoutine> _routines = [];
    private DatabaseRoutine? _selected;
    private RoutineSqlPreparation? _analysisPreparation;
    public long Revision { get; private set; }
    private void AdvanceRevision() { Revision++; OnPropertyChanged(nameof(Revision)); }
    public IReadOnlyList<RoutineParameterViewModel> Parameters { get; private set; } = [];
    public string AnalysisHint { get; private set; } = "Válassz függvényt a SELECT előkészítéséhez.";
    public bool CanPrepareAnalysis => _analysisPreparation is not null;

    public string BuildAnalysisSql()
    {
        RefreshConnection();
        if (IsBusy || _analysisPreparation is null) throw new InvalidOperationException(AnalysisHint);
        return _analysisPreparation.BuildSql(Parameters.Select(p => p.SqlValue).ToArray());
    }

    private void PrepareAnalysis()
    {
        _analysisPreparation = null;
        Parameters = [];
        AnalysisHint = "Válassz függvényt a SELECT előkészítéséhez.";
        if (!string.IsNullOrEmpty(Definition))
        {
            try
            {
                _analysisPreparation = RoutineSqlPreparation.Parse(Definition);
                Parameters = _analysisPreparation.Parameters.Select(p => new RoutineParameterViewModel(p.Name, p.Type)).ToArray();
                foreach (var parameter in Parameters) parameter.PropertyChanged += (_, _) => AdvanceRevision();
                AnalysisHint = "Add meg a tesztértékeket, majd kattints a Kiválasztott rutin optimalizálása gombra. Szöveget és dátumot aposztrófok közé írj, például '2025-01-01'. A rutin SELECT törzsét elemezzük; mentéshez a paramétereket megőrző átírásokat használjuk.";
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { AnalysisHint = ex.Message; }
        }
        OnPropertyChanged(nameof(Parameters));
        OnPropertyChanged(nameof(AnalysisHint));
        OnPropertyChanged(nameof(CanPrepareAnalysis));
    }

    public RoutineBrowserViewModel(IRoutineCatalogService service, DatabaseSession session)
    {
        _service = service;
        _session = session;
        _connectionVersion = session.Version;
        SearchCommand = new AsyncRelayCommand(SearchAsync);
        CancelCommand = new AsyncRelayCommand(() => { Cancel(); return Task.CompletedTask; });
    }

    public ICommand SearchCommand { get; }
    public ICommand CancelCommand { get; }
    public bool IsBusy => _operation is not null;
    public bool CanSearch => !IsBusy && _session.HasConfiguration;
    public string NameFilter { get => _name; set { if (_name == value) return; _name = value; ClearResults(); Status = "A keresés feltételei megváltoztak. Indíts új keresést."; OnPropertyChanged(); } }
    public string SchemaFilter { get => _schema; set { if (_schema == value) return; _schema = value; ClearResults(); Status = "A keresés feltételei megváltoztak. Indíts új keresést."; OnPropertyChanged(); } }
    public string Definition { get => _definition; private set { _definition = value; PrepareAnalysis(); AdvanceRevision(); OnPropertyChanged(); OnPropertyChanged(nameof(HasDefinition)); } }
    public bool HasDefinition => !string.IsNullOrEmpty(Definition);
    public string Status { get => _status; private set { _status = value; OnPropertyChanged(); } }
    public IReadOnlyList<DatabaseRoutine> Routines { get => _routines; private set { _routines = value; OnPropertyChanged(); } }
    public DatabaseRoutine? SelectedRoutine
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            Cancel();
            _selected = value;
            Definition = "";
            OnPropertyChanged();
            if (value is not null && Routines.Contains(value)) _ = LoadDefinitionAsync(value);
        }
    }

    public void RefreshConnection()
    {
        if (_connectionVersion != _session.Version)
        {
            _connectionVersion = _session.Version;
            ClearResults();
            Status = "A kapcsolat megváltozott. Indíts új keresést.";
        }
        NotifyAvailability();
    }

    public void Cancel()
    {
        var previous = _operation;
        _operation = null;
        previous?.Cancel();
        if (previous is not null) Status = "A lekérés megszakítva.";
        NotifyAvailability();
    }

    private void ClearResults()
    {
        Cancel();
        _selected = null;
        OnPropertyChanged(nameof(SelectedRoutine));
        Definition = "";
        Routines = [];
    }

    public void Reset()
    {
        ClearResults();
        Status = "Keress függvényt vagy eljárást, majd válaszd ki és add meg a tesztértékeket.";
    }

    private void NotifyAvailability()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanSearch));
    }

    public async Task SearchAsync()
    {
        RefreshConnection();
        if (!CanSearch) return;
        ClearResults();
        string name = NameFilter.Trim(), schema = SchemaFilter.Trim();
        await RunAsync("Függvények és eljárások keresése…", async (options, password, token) =>
        {
            var results = await _service.SearchAsync(options, password, name, schema, token);
            return () =>
            {
                Routines = results.Take(PostgreSqlRoutineCatalogService.ResultLimit).ToArray();
                Status = results.Count == 0 ? "Nincs a feltételeknek megfelelő függvény vagy eljárás."
                    : results.Count > PostgreSqlRoutineCatalogService.ResultLimit ? "Az első 200 találat látható. Szűkítsd a keresést névvel vagy sémával."
                    : $"{results.Count} találat. Válassz egy elemet a definíció megnyitásához.";
            };
        });
    }

    private Task LoadDefinitionAsync(DatabaseRoutine routine) => RunAsync("A definíció betöltése…", async (options, password, token) =>
    {
        string? sql = await _service.GetDefinitionAsync(options, password, routine, token);
        // A tárolt SQL/PLpgSQL törzset és annak saját formázását megőrizzük.
        return () =>
        {
            Definition = sql ?? "";
            Status = sql is null ? "Az elem megszűnt vagy megváltozott. Indíts új keresést."
                : $"Betöltve: {routine.Signature}. A definíció megjelenítése nem futtatja a rutint.";
        };
    });

    private async Task RunAsync(string status, Func<DatabaseConnectionOptions, string, CancellationToken, Task<Action>> work)
    {
        if (!_session.HasConfiguration || _connectionVersion != _session.Version) { RefreshConnection(); return; }
        var (options, password) = _session.GetConnectionDetails();
        long version = _session.Version;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        _operation = cancellation;
        Status = status;
        NotifyAvailability();
        bool IsCurrent() => _operation == cancellation && _session.Version == version;
        try
        {
            var publish = await work(options, password, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (IsCurrent()) publish();
        }
        catch (OperationCanceledException)
        {
            if (IsCurrent()) Status = "A lekérés megszakadt vagy túllépte az időkorlátot. Próbáld újra.";
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineBrowser", ex);
            if (IsCurrent()) Status = "A lekérés nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat. A részleteket a napló tartalmazza.";
        }
        finally
        {
            if (_operation == cancellation) _operation = null;
            RefreshConnection();
        }
    }
}

public sealed class RoutineParameterViewModel(string name, string type) : ViewModelBase
{
    private string _sqlValue = "";
    public string Label => $"{name} ({type})";
    public string SqlValue { get => _sqlValue; set { _sqlValue = value; OnPropertyChanged(); } }
}
