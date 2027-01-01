using CommunityToolkit.Mvvm.ComponentModel;
using SqlPlanVisualizer.Core.Models.History;
using CommunityToolkit.Mvvm.Input;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>A törlés megerősítésekor felsorolt fájlok. Később nem kerülhet új fájl a listába.</summary>
public sealed record HistoryDeleteRequest(string Directory, IReadOnlyList<LoadedHistoryEntry> Entries);

/// <summary>A gyors munkafelület előzményei. Pillanatkép megnyitásakor csak a megjelenítő visszahívás fut.</summary>
public sealed class QuickHistoryViewModel : ObservableObject
{
    private readonly UserSettingsService _settings;
    private readonly AnalysisHistoryService _history;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Func<bool, AnalysisHistoryEntry?>? _capture;
    private Action<AnalysisHistoryEntry>? _open;
    private Func<AnalysisHistoryEntry, Task>? _export;
    private Func<HistoryDeleteRequest, Task<bool>>? _confirmDelete;
    private LoadedHistoryEntry? _selectedEntry;
    private bool _includeSources, _preferencesLoaded, _automaticSaving;
    private int _pending;
    private string? _loadedDirectory;
    private string _directory = "", _statusMessage = "Az előzmények a fül megnyitásakor töltődnek be.", _errorMessage = "";

    /// <summary>Beköti az előzményparancsokat és a fájlszolgáltatásokat; betöltés csak a külön kéréskor indul.</summary>
    public QuickHistoryViewModel(UserSettingsService? settings = null, AnalysisHistoryService? history = null)
    {
        _settings = settings ?? new UserSettingsService();
        _history = history ?? new AnalysisHistoryService();
        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        SaveCommand = new AsyncRelayCommand(SaveCurrentAsync);
        OpenCommand = new AsyncRelayCommand(OpenSelectedAsync);
        ExportPdfCommand = new AsyncRelayCommand(ExportSelectedAsync);
        DeleteSelectedCommand = new AsyncRelayCommand(DeleteSelectedAsync);
        DeleteAllCommand = new AsyncRelayCommand(DeleteAllAsync);
    }

    public ObservableCollection<LoadedHistoryEntry> Entries { get; } = new();
    public ObservableCollection<string> Errors { get; } = new();
    public ICommand RefreshCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand OpenCommand { get; }
    public ICommand ExportPdfCommand { get; }
    public ICommand DeleteSelectedCommand { get; }
    public ICommand DeleteAllCommand { get; }
    public bool IsBusy => _pending > 0;
    public bool CanInteract => !IsBusy;
    public bool HasSelection => SelectedEntry is not null && !IsBusy;
    public bool HasEntries => Entries.Count > 0 && !IsBusy;
    public bool AutomaticSaving => _automaticSaving;
    public string Directory => _directory;
    public string SettingsSummary => $"Automatikus mentés: {(AutomaticSaving ? "bekapcsolva" : "kikapcsolva")} · Mappa: {Directory}";
    public string StatusMessage { get => _statusMessage; private set { SetProperty(ref _statusMessage, value); } }
    public string ErrorMessage { get => _errorMessage; private set { SetProperty(ref _errorMessage, value); } }
    public bool IncludeSources
    {
        get => _includeSources;
        set { SetProperty(ref _includeSources, value); }
    }
    public LoadedHistoryEntry? SelectedEntry
    {
        get => _selectedEntry;
        set { _selectedEntry = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasSelection)); }
    }

    /// <summary>A fájlkezelést a munkaterület pillanatkép- és megjelenítő műveleteihez, valamint az ablak párbeszédeihez köti.</summary>
    public void Configure(Func<bool, AnalysisHistoryEntry?> capture, Action<AnalysisHistoryEntry> open,
        Func<AnalysisHistoryEntry, Task> export, Func<HistoryDeleteRequest, Task<bool>> confirmDelete)
    {
        _capture = capture;
        _open = open;
        _export = export;
        _confirmDelete = confirmDelete;
    }

    /// <summary>Beolvassa a mentési mappát a beállításokból, majd frissíti a mentett elemzések listáját.</summary>
    public Task LoadAsync() => RunAsync(async () =>
    {
        await ReadSettingsAsync(refreshPreferences: false);
        await LoadDirectoryAsync();
    }, "Nem sikerült betölteni az előzményeket.");

    /// <summary>A beállításablak bezárása után az előzmények helyét és mentési opcióit is újraolvassa.</summary>
    public Task ReloadSettingsAsync() => RunAsync(async () =>
    {
        await ReadSettingsAsync(refreshPreferences: true);
        await LoadDirectoryAsync();
    }, "Nem sikerült frissíteni a beállításokat és az előzményeket.");

    /// <summary>A kattintáskor látható elemzésből készít pillanatképet, majd a sorosított fájlműveletekhez adja.</summary>
    public Task SaveCurrentAsync()
    {
        AnalysisHistoryEntry? captured;
        try { captured = _capture?.Invoke(IncludeSources); }
        catch (Exception ex) { Fail("Nem sikerült előkészíteni az előzménymentést.", ex); return Task.CompletedTask; }
        if (captured is null) { StatusMessage = "Előbb készíts egy elemzést vagy mérést."; return Task.CompletedTask; }
        return RunAsync(async () =>
        {
            await ReadSettingsAsync(refreshPreferences: false);
            await SaveEntryAsync(captured);
            StatusMessage = "Az elemzés mentése elkészült.";
        }, "Nem sikerült elmenteni az elemzést.");
    }

    /// <summary>Sikeres elemzés vagy mérés után egyszer hívható, korábbi eredmények megjelenítésekor nem.</summary>
    public Task RecordAnalysisAsync(Func<bool, AnalysisHistoryEntry?> capture)
    {
        // A beállítások beolvasása és más műveletek megvárása előtt rögzítjük az aktuális kijelölést.
        AnalysisHistoryEntry? captured;
        try { captured = capture(true); }
        catch (Exception ex) { Fail("Nem sikerült előkészíteni az automatikus mentést.", ex); return Task.CompletedTask; }
        if (captured is null) return Task.CompletedTask;
        return RunAsync(async () =>
        {
            var settings = await ReadSettingsAsync(refreshPreferences: false);
            if (!settings.SaveAnalysisHistory) return;
            if (!settings.IncludeSourceFiles) HistorySnapshot.RemoveSources(captured);
            await SaveEntryAsync(captured);
            StatusMessage = "Az elemzés automatikusan elmentve.";
        }, "Nem sikerült automatikusan elmenteni az elemzést.");
    }

    /// <summary>Újraolvassa a kijelölt fájlt és ellenőrzi az azonosítóját, mielőtt visszaadja a fő munkaterületnek.</summary>
    public Task OpenSelectedAsync()
    {
        var selected = SelectedEntry;
        return RunAsync(async () =>
        {
            if (selected is null || _open is null) { StatusMessage = "Válassz egy mentett elemzést."; return; }
            var entry = await _history.LoadAsync(selected.FilePath);
            if (entry.Id != selected.Entry.Id) throw new IOException("Az előzményfájl megváltozott. Frissítsd a listát.");
            _open(entry);
            StatusMessage = "Mentett elemzés megnyitva. Az SQL-szerkesztő tartalma megmaradt.";
        }, "Nem sikerült megnyitni a mentett elemzést.");
    }

    /// <summary>A kiválasztott pillanatképet a főablak PDF-mentési visszahívásának adja.</summary>
    public Task ExportSelectedAsync()
    {
        var selected = SelectedEntry;
        return RunAsync(async () =>
        {
            if (selected is null || _export is null) { StatusMessage = "Válassz egy mentett elemzést a PDF-exporthoz."; return; }
            await _export(selected.Entry);
        }, "Nem sikerült elkészíteni a PDF-et.");
    }

    /// <summary>Megerősítés után a kijelölt fájlt törli, majd újraolvassa a listát.</summary>
    public Task DeleteSelectedAsync()
    {
        var selected = SelectedEntry;
        return RunAsync(async () =>
        {
            if (selected is null) { StatusMessage = "Válaszd ki a törlendő előzményt."; return; }
            string directory = Path.GetDirectoryName(selected.FilePath)!;
            if (_confirmDelete is null || !await _confirmDelete(new(directory, new[] { selected }))) return;
            bool deleted = await _history.DeleteAsync(selected);
            Entries.Remove(selected);
            if (ReferenceEquals(SelectedEntry, selected)) SelectedEntry = Entries.FirstOrDefault();
            await ReadSettingsAsync(refreshPreferences: false);
            await LoadDirectoryAsync();
            StatusMessage = deleted ? "A kijelölt előzmény törölve." : "Az előzmény fájlja már nem található.";
        }, "Nem sikerült törölni az előzményt.");
    }

    /// <summary>A megerősítéskor ismert fájlokat törli; a később létrejött előzmények nem kerülnek a célok közé.</summary>
    public Task DeleteAllAsync() => RunAsync(async () =>
    {
        await ReadSettingsAsync(refreshPreferences: false);
        string directory = Directory;
        var listing = await _history.LoadAllAsync(directory);
        var targets = listing.Entries.ToArray();
        if (targets.Length == 0) { await LoadDirectoryAsync(); StatusMessage = "Nincs törölhető előzmény."; return; }
        if (_confirmDelete is null || !await _confirmDelete(new(directory, targets))) return;
        int deleted = 0;
        var failures = new List<string>();
        foreach (var target in targets)
        {
            try
            {
                if (await _history.DeleteAsync(target)) deleted++;
                var displayed = Entries.FirstOrDefault(x => x.FilePath == target.FilePath && x.Entry.Id == target.Entry.Id);
                if (displayed is not null) Entries.Remove(displayed);
                if (SelectedEntry?.Entry.Id == target.Entry.Id) SelectedEntry = Entries.FirstOrDefault();
            }
            catch (Exception ex) { failures.Add($"{Path.GetFileName(target.FilePath)}: {ex.Message}"); }
        }
        await LoadDirectoryAsync();
        foreach (string failure in failures) Errors.Add(failure);
        ErrorMessage = string.Join(Environment.NewLine, Errors);
        StatusMessage = $"Törölt előzmények: {deleted}." + (failures.Count > 0 ? $" Sikertelen törlések: {failures.Count}." : "");
    }, "Nem sikerült törölni az előzményeket.");

    /// <summary>Betölti és ellenőrzi a mentési mappát, a felületi opciókat pedig szükség szerint frissíti.</summary>
    private async Task<SqlPlanVisualizer.Core.Models.UserSettings> ReadSettingsAsync(bool refreshPreferences)
    {
        var settings = await _settings.LoadAsync();
        if (string.IsNullOrWhiteSpace(settings.HistoryDirectory) || !Path.IsPathFullyQualified(settings.HistoryDirectory))
            throw new ArgumentException("Az előzményekhez teljes mappaútvonalat kell megadni a beállításokban.");
        _directory = settings.HistoryDirectory;
        _automaticSaving = settings.SaveAnalysisHistory;
        if (!_preferencesLoaded || refreshPreferences) IncludeSources = settings.IncludeSourceFiles;
        _preferencesLoaded = true;
        OnPropertyChanged(nameof(Directory)); OnPropertyChanged(nameof(AutomaticSaving)); OnPropertyChanged(nameof(SettingsSummary));
        return settings;
    }

    /// <summary>Lemezre menti a pillanatképet és időrendben beilleszti a látható listába.</summary>
    private async Task SaveEntryAsync(AnalysisHistoryEntry entry)
    {
        string path = await _history.SaveAsync(entry, Directory);
        if (!string.Equals(_loadedDirectory, Path.GetFullPath(Directory), StringComparison.OrdinalIgnoreCase))
        {
            await LoadDirectoryAsync();
            return;
        }
        int index = 0;
        while (index < Entries.Count && Entries[index].Entry.CreatedAt >= entry.CreatedAt) index++;
        var saved = new LoadedHistoryEntry(Path.GetFullPath(path), entry);
        Entries.Insert(index, saved);
        SelectedEntry ??= saved;
        ErrorMessage = string.Join(Environment.NewLine, Errors);
        OnPropertyChanged(nameof(HasEntries));
    }

    /// <summary>A hibás fájlok elkülönítésével frissíti a listát, lehetőség szerint megtartva a kijelölést.</summary>
    private async Task LoadDirectoryAsync()
    {
        var selectedId = SelectedEntry?.Entry.Id;
        var result = await _history.LoadAllAsync(Directory);
        _loadedDirectory = Path.GetFullPath(Directory);
        Entries.Clear();
        foreach (var item in result.Entries) Entries.Add(item);
        Errors.Clear();
        foreach (string error in result.Errors) Errors.Add(error);
        SelectedEntry = Entries.FirstOrDefault(x => x.Entry.Id == selectedId) ?? Entries.FirstOrDefault();
        ErrorMessage = string.Join(Environment.NewLine, Errors);
        StatusMessage = $"Betöltött előzmények: {Entries.Count}." + (Errors.Count > 0 ? $" Hibás fájlok: {Errors.Count}." : "");
        OnPropertyChanged(nameof(HasEntries));
    }

    /// <summary>Szemaforral sorosítja az előzményműveleteket, hogy a listázás, mentés és törlés ne versenyezzen.</summary>
    private async Task RunAsync(Func<Task> action, string error)
    {
        Interlocked.Increment(ref _pending);
        NotifyBusy();
        await _gate.WaitAsync();
        try { ErrorMessage = ""; await action(); }
        catch (Exception ex) { Fail(error, ex); }
        finally { _gate.Release(); Interlocked.Decrement(ref _pending); NotifyBusy(); }
    }

    /// <summary>A részletes hibát naplózza, a felületen pedig a művelethez illő üzenetet állít be.</summary>
    private void Fail(string message, Exception ex)
    {
        DiagnosticLog.Default.Write(nameof(QuickHistoryViewModel), ex);
        ErrorMessage = $"{message} {ex.Message}";
        StatusMessage = message;
    }

    /// <summary>A függő műveletek számából frissíti az előzménygombok elérhetőségét.</summary>
    private void NotifyBusy()
    {
        OnPropertyChanged(nameof(IsBusy)); OnPropertyChanged(nameof(CanInteract));
        OnPropertyChanged(nameof(HasSelection)); OnPropertyChanged(nameof(HasEntries));
    }
}
