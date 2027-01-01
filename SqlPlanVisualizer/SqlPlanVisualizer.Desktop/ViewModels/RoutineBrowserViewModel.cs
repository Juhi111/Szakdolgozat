using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;
using CommunityToolkit.Mvvm.Input;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Név/séma szerinti keresés és egy kijelölt rutin definíciójának betöltése; a mérés a közös rutinos munkamenetben történik.</summary>
public sealed partial class RoutineBrowserViewModel : ObservableObject
{
    private readonly IRoutineCatalogService _service;
    private readonly DatabaseSession _session;
    private CancellationTokenSource? _operation;
    private long _connectionVersion;
    private string _definition = "", _status = "Keress rutinokat név vagy séma alapján. A kijelölt rutin definícióját külön töltjük be.";
    private IReadOnlyList<DatabaseRoutine> _routines = [];
    private DatabaseRoutine? _selected;
    private readonly IRoutineOptimizationService _optimization;
    private RoutineOptimizationPlan? _plan;
    public string AnalysisHint { get; private set; } = "Válassz függvényt vagy eljárást az optimalizáláshoz.";
    public bool CanPrepareAnalysis => _plan is { HasChanges: true, CanTest: true };

    /// <summary>A feldolgozott rutin alapján állítja be a megnyithatóságot és az esetleges tiltás okát.</summary>
    private void SetPreparedPlan(RoutineOptimizationPlan? plan)
    {
        _plan = plan;
        AnalysisHint = plan is null ? "Válassz függvényt vagy eljárást az optimalizáláshoz."
            : !plan.HasChanges ? "A jelenlegi szabályok nem találtak átírható SQL-t ebben a rutinban. " + string.Join(" ", plan.Notices)
            : !plan.CanTest ? plan.TestBlockReason
            : "A javaslatot a Rutinok fülön nyithatod meg. A tesztértékeket ott adhatod meg.";
        OnPropertyChanged(nameof(AnalysisHint));
        OnPropertyChanged(nameof(CanPrepareAnalysis));
    }

    /// <summary>A katalóguskeresést és az egyedi definíció előkészítését a közös kapcsolatból indítja.</summary>
    public RoutineBrowserViewModel(IRoutineCatalogService service, DatabaseSession session, IRoutineOptimizationService? optimization = null)
    {
        _service = service;
        _session = session;
        _optimization = optimization ?? new RoutineOptimizationService();
        _connectionVersion = session.Version;
        SearchCommand = new AsyncRelayCommand(SearchAsync);
        CancelCommand = new RelayCommand(Cancel);
    }

    public ICommand SearchCommand { get; }
    public ICommand CancelCommand { get; }
    public bool IsBusy => _operation is not null;
    public bool CanSearch => !IsBusy;
    [ObservableProperty] private string _nameFilter = "";
    [ObservableProperty] private string _schemaFilter = "";
    partial void OnNameFilterChanged(string value) => FiltersChanged();
    partial void OnSchemaFilterChanged(string value) => FiltersChanged();
    /// <summary>Szűrőváltáskor eldobja a korábbi listát és definíciót.</summary>
    private void FiltersChanged()
    {
        ClearResults();
        Status = "A keresés feltételei megváltoztak. Indíts új keresést.";
    }
    public string Definition { get => _definition; private set { _definition = value; SetPreparedPlan(null); OnPropertyChanged(); OnPropertyChanged(nameof(HasDefinition)); } }
    public bool HasDefinition => !string.IsNullOrEmpty(Definition);
    public string Status { get => _status; private set { _status = value; HasStatusWarning = false; OnPropertyChanged(); OnPropertyChanged(nameof(HasStatusWarning)); } }
    public bool HasStatusWarning { get; private set; }
    private void Warn(string message) { Status = message; HasStatusWarning = true; OnPropertyChanged(nameof(HasStatusWarning)); }
    public IReadOnlyList<DatabaseRoutine> Routines { get => _routines; private set { SetProperty(ref _routines, value); } }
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

    /// <summary>Kapcsolatváltáskor érvényteleníti a másik adatbázishoz tartozó találatokat.</summary>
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

    /// <summary>A korábbi kérés többé nem publikálhat, akkor sem, ha a szolgáltatás későn reagál a megszakításra.</summary>
    public void Cancel()
    {
        var previous = _operation;
        _operation = null;
        previous?.Cancel();
        if (previous is not null) Status = "A lekérés megszakítva.";
        NotifyAvailability();
    }

    /// <summary>Törli a kijelölést, a definíciót és az előkészítést az aktív lekérés megszakítása után.</summary>
    private void ClearResults()
    {
        Cancel();
        _selected = null;
        OnPropertyChanged(nameof(SelectedRoutine));
        Definition = "";
        Routines = [];
    }

    /// <summary>A böngészőt üres, új keresésre kész állapotba teszi.</summary>
    public void Reset()
    {
        ClearResults();
        Status = "Keress függvényt vagy eljárást, majd nyisd meg a javaslatát a Rutinok fülön.";
    }

    /// <summary>A keresőgombok és a folyamatjelzés kötéseit frissíti.</summary>
    private void NotifyAvailability()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanSearch));
    }

    /// <summary>Név/séma alapján olcsó katalóguslistát kér; definíciót csak a később kijelölt elemhez tölt.</summary>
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
        await RunAsync("Függvények és eljárások keresése…", async (options, password, token) =>
        {
            var results = await _service.SearchAsync(options, password, name, schema, token);
            return () =>
            {
                Routines = results.Take(PostgreSqlRoutineCatalogService.ResultLimit).ToArray();
                Status = results.Count == 0 ? "Nincs a feltételeknek megfelelő függvény vagy eljárás."
                    : results.Count > PostgreSqlRoutineCatalogService.ResultLimit ? $"Az első {PostgreSqlRoutineCatalogService.ResultLimit} találat látható. Szűkítsd a keresést névvel vagy sémával."
                    : $"{results.Count} találat. Válassz egy elemet a definíció megnyitásához.";
            };
        });
    }

    /// <summary>Betölti a kijelölt rutin forrását és előzetesen ellenőrzi az átírhatóságát, futtatás nélkül.</summary>
    private Task LoadDefinitionAsync(DatabaseRoutine routine) => RunAsync("A definíció betöltése…", async (options, password, token) =>
    {
        string? sql = await _service.GetDefinitionAsync(options, password, routine, token);
        RoutineOptimizationPlan? plan = null;
        string? preparationError = null;
        if (sql is not null)
        {
            try { plan = await _optimization.PrepareAsync(new(routine, sql), options, password, token); }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException) { preparationError = ex.Message; }
        }
        // A tárolt SQL/PLpgSQL törzset és annak saját formázását megőrizzük.
        return () =>
        {
            Definition = sql ?? "";
            SetPreparedPlan(plan);
            if (preparationError is not null) { AnalysisHint = preparationError; OnPropertyChanged(nameof(AnalysisHint)); }
            Status = sql is null ? "Az elem megszűnt vagy megváltozott. Indíts új keresést."
                : $"Betöltve: {routine.Signature}. A definíció megjelenítése nem futtatja a rutint.";
        };
    });

    /// <summary>Közös időkorlátot és kérésazonosságot ad a keresésnek/betöltésnek; a visszaadott publikáló műveletet csak aktuális kérésnél hívja.</summary>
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

public sealed partial class RoutineParameterViewModel(string name, string type) : ObservableObject
{
    [ObservableProperty]
    private string _sqlValue = "";
    public string Label => $"{name} ({type})";
}
