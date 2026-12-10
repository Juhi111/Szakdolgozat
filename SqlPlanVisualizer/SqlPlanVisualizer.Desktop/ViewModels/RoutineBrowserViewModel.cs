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
    private string _name = "", _schema = "", _definition = "", _status = "Név nélkül az átírható rutinokat keressük. Névvel vagy névrészlettel minden egyező rutint megnyithatsz.";
    private IReadOnlyList<DatabaseRoutine> _routines = [];
    private DatabaseRoutine? _selected;
    private readonly IRoutineOptimizationService _optimization;
    private RoutineOptimizationPlan? _plan;
    public long Revision { get; private set; }
    private void AdvanceRevision() { Revision++; OnPropertyChanged(nameof(Revision)); }
    public IReadOnlyList<RoutineParameterViewModel> Parameters { get; private set; } = [];
    public string AnalysisHint { get; private set; } = "Válassz függvényt vagy eljárást az optimalizáláshoz.";
    public bool CanPrepareAnalysis => _plan is not null;

    private void PrepareAnalysis()
    {
        _plan = null;
        Parameters = [];
        AnalysisHint = "Válassz függvényt vagy eljárást az optimalizáláshoz.";
        if (!string.IsNullOrEmpty(Definition))
        {
            try
            {
                _plan = _optimization.Prepare(new RoutineSource(SelectedRoutine!, Definition));
                Parameters = _plan.Parameters.Select(p => new RoutineParameterViewModel(p.Name, p.SqlType)).ToArray();
                foreach (var parameter in Parameters) parameter.PropertyChanged += (_, _) => AdvanceRevision();
                AnalysisHint = !_plan.HasChanges ? "A jelenlegi szabályok nem találtak átírható SQL-t ebben a rutinban. " + string.Join(" ", _plan.Notices)
                    : !_plan.CanTest ? _plan.TestBlockReason
                    : "A rutinból kiemelt SELECT-ekhez készítünk javaslatot. A megadott tesztértékekkel ezeket mérjük a kijelölt adatbázison. A rutin mentése külön lépés.";
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { AnalysisHint = ex.Message; }
        }
        OnPropertyChanged(nameof(Parameters));
        OnPropertyChanged(nameof(AnalysisHint));
        OnPropertyChanged(nameof(CanPrepareAnalysis));
    }

    public RoutineBrowserViewModel(IRoutineCatalogService service, DatabaseSession session, IRoutineOptimizationService? optimization = null)
    {
        _service = service;
        _session = session;
        _optimization = optimization ?? new RoutineOptimizationService();
        _connectionVersion = session.Version;
        SearchCommand = new AsyncRelayCommand(SearchAsync);
        CancelCommand = new AsyncRelayCommand(() => { Cancel(); return Task.CompletedTask; });
    }

    public ICommand SearchCommand { get; }
    public ICommand CancelCommand { get; }
    public bool IsBusy => _operation is not null;
    public bool CanSearch => !IsBusy;
    public string NameFilter { get => _name; set { if (_name == value) return; _name = value; ClearResults(); Status = "A keresés feltételei megváltoztak. Indíts új keresést."; OnPropertyChanged(); } }
    public string SchemaFilter { get => _schema; set { if (_schema == value) return; _schema = value; ClearResults(); Status = "A keresés feltételei megváltoztak. Indíts új keresést."; OnPropertyChanged(); } }
    public string Definition { get => _definition; private set { _definition = value; PrepareAnalysis(); AdvanceRevision(); OnPropertyChanged(); OnPropertyChanged(nameof(HasDefinition)); } }
    public bool HasDefinition => !string.IsNullOrEmpty(Definition);
    public string Status { get => _status; private set { _status = value; HasStatusWarning = false; OnPropertyChanged(); OnPropertyChanged(nameof(HasStatusWarning)); } }
    public bool HasStatusWarning { get; private set; }
    private void Warn(string message) { Status = message; HasStatusWarning = true; OnPropertyChanged(nameof(HasStatusWarning)); }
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
        if (!_session.HasConfiguration)
        {
            Warn("Nincs kiválasztott adatbázis-kapcsolat. Nyisd meg a Kapcsolat beállítása ablakot, majd válaszd a Kapcsolat használata gombot.");
            return;
        }
        ClearResults();
        string name = NameFilter.Trim(), schema = SchemaFilter.Trim();
        if (name.Length == 0)
        {
            await SearchOptimizableAsync(schema);
            return;
        }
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

    private Task SearchOptimizableAsync(string schema) => RunAsync("Átírható rutinok keresése: a definíciók beolvasása és vizsgálata…", async (options, password, token) =>
    {
        IReadOnlyList<RoutineSource> sources;
        bool limitedSource = false;
        if (_service is IRoutineScanCatalogService catalog)
            sources = await catalog.ListAllAsync(options, password, schema, token);
        else
        {
            var routines = await _service.SearchAsync(options, password, "", schema, token);
            limitedSource = routines.Count > PostgreSqlRoutineCatalogService.ResultLimit;
            var loaded = new List<RoutineSource>();
            foreach (var routine in routines)
            {
                token.ThrowIfCancellationRequested();
                var definition = await _service.GetDefinitionAsync(options, password, routine, token);
                if (definition is not null) loaded.Add(new(routine, definition));
            }
            sources = loaded;
        }
        var result = await Task.Run(() =>
        {
            var matching = new List<DatabaseRoutine>();
            int unchanged = 0, unsupported = 0;
            foreach (var source in sources)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (_optimization.Prepare(source).HasChanges) matching.Add(source.Routine);
                    else unchanged++;
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
                {
                    unsupported++;
                    DiagnosticLog.Default.Write("RoutineBrowser.Prepare", ex);
                }
            }
            token.ThrowIfCancellationRequested();
            return (Matching: matching, Unchanged: unchanged, Unsupported: unsupported);
        }, token);
        return () =>
        {
            Routines = result.Matching.Take(PostgreSqlRoutineCatalogService.ResultLimit).ToArray();
            Status = result.Matching.Count == 0 ? $"Nincs átírható rutin a vizsgált {sources.Count} definíció között. Név szerinti kereséssel bármelyik rutint megnyithatod."
                : $"{sources.Count} rutinból {result.Matching.Count} átírható. Válassz egy elemet a definíció megnyitásához.";
            if (result.Matching.Count > PostgreSqlRoutineCatalogService.ResultLimit)
                Status += " Az első 200 találat látható. Szűkítsd a keresést sémával vagy névvel.";
            if (result.Unchanged > 0) Status += $" {result.Unchanged} rutinban nincs alkalmazható átírás.";
            if (result.Unsupported > 0) Status += $" {result.Unsupported} definíciót nem sikerült feldolgozni.";
            if (limitedSource) Status += " A katalógusszolgáltatás korlátozott találati listáját vizsgáltuk.";
        };
    });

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
            if (IsCurrent()) Warn("A lekérés megszakadt vagy túllépte az időkorlátot. Szűkítsd a keresést sémával vagy névvel, majd próbáld újra.");
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineBrowser", ex);
            if (IsCurrent()) Warn("Az adatbázis lekérése nem sikerült. Ellenőrizd, hogy elérhető-e a szerver, helyesek-e a kapcsolat adatai és van-e olvasási jogosultságod. A részleteket a napló tartalmazza.");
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
