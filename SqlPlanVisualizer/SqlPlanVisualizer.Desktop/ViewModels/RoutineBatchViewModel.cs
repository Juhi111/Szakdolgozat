using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using CommunityToolkit.Mvvm.Input;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Egy vagy több rutin SELECT-jeinek közös előkészítési, mérési és mentési munkamenete.</summary>
public sealed class RoutineBatchViewModel : ObservableObject
{
    private static readonly TimeSpan ApplyTimeout = TimeSpan.FromSeconds(60);
    private readonly IRoutineCatalogService _catalog;
    private readonly DatabaseSession _sourceSession;
    private readonly IRoutineOptimizationService _service;
    private CancellationTokenSource? _operation;
    // A kapcsolat és a munkamenet külön változhat; mindkettőt rögzítjük a folyamat indításakor.
    private long _sourceVersion, _revision;
    private string _schema = "", _name = "", _status = "Keress rutinokat, majd jelöld ki a vizsgálandókat.";
    private int _stage;
    private bool _isApplying, _hasReviewed;
    private RoutineOptimizationItemViewModel? _selected;

    /// <summary>A három lépés parancsait a közös rutinműveletekhez köti, és rögzíti az induló kapcsolatverziót.</summary>
    public RoutineBatchViewModel(IRoutineCatalogService catalog, DatabaseSession sourceSession, IRoutineOptimizationService service)
    {
        _catalog = catalog;
        _sourceSession = sourceSession;
        _service = service;
        _sourceVersion = sourceSession.Version;
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        PrepareSelectedCommand = new AsyncRelayCommand(PrepareSelectedAsync);
        ReviewCommand = new AsyncRelayCommand(ReviewAsync);
        SaveSelectedCommand = new AsyncRelayCommand(SaveSelectedAsync);
        ShowItemCommand = new RelayCommand<RoutineOptimizationItemViewModel>(item =>
        {
            if (IsBusy || !Items.Contains(item!)) return;
            SelectedItem = item;
            Stage = 1;
        });
        CancelCommand = new RelayCommand(Cancel);
    }

    public Func<RoutineSqlChange, RoutineCaseTestReport, Task>? PlansRequested { get; set; }
    public ICommand ScanCommand { get; }
    public ICommand PrepareSelectedCommand { get; }
    public ICommand ReviewCommand { get; }
    public ICommand SaveSelectedCommand { get; }
    public ICommand ShowItemCommand { get; }
    public ICommand CancelCommand { get; }
    public bool IsBusy => _operation is not null;
    public bool IsApplying => _isApplying;
    private bool _isBlockedBySql;
    internal bool IsBlockedBySql
    {
        get => _isBlockedBySql;
        set
        {
            if (_isBlockedBySql == value) return;
            _isBlockedBySql = value;
            RefreshAvailability();
        }
    }
    public bool CanScan => !IsBusy && !IsBlockedBySql && _sourceSession.HasConfiguration;
    public bool CanPrepareSelected => CanScan && Candidates.Any(item => item.IsSelected);
    public bool CanReview => CanScan && Items.Any(item => item.Plan.CanTest && item.Plan.HasChanges && !item.IsFinished);
    public bool CanSaveSelected => CanScan && Items.Any(item => item.IsSelectedForSave && item.CanSaveVerified);
    public bool CanOpenReview => CanScan && Items.Count > 0;
    public bool CanOpenSummary => CanScan && (_hasReviewed || HasReports || Skipped.Count > 0);
    public string SelectionSummary => $"{Candidates.Count(item => item.IsSelected)} rutin kijelölve";
    public string SaveSummary => $"{Items.Count(item => item.CanSaveVerified)} rutin menthető; {Items.Count(item => item.IsSelectedForSave && item.CanSaveVerified)} kijelölve mentésre.";
    public int Stage
    {
        get => _stage;
        set
        {
            if (!IsBusy && value is >= 0 and <= 2)
                SetProperty(ref _stage, value);
        }
    }
    /// <summary>Belső folyamatlépés után a foglaltságtól függetlenül a megfelelő lapot mutatja.</summary>
    private void ShowStage(int value)
    {
        _stage = value;
        OnPropertyChanged(nameof(Stage));
    }
    public IReadOnlyList<RoutineSelectionViewModel> Candidates { get; private set; } = [];
    public string NameFilter
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            Reset();
            Status = "A névszűrő megváltozott. Indíts új keresést.";
            OnPropertyChanged();
        }
    }
    public bool HasReports => Items.Any(item => item.Report is not null);
    public string SourceSummary => !_sourceSession.HasConfiguration ? "Nincs forráskapcsolat." : Describe(_sourceSession.GetConnectionDetails().Options);
    public string SchemaFilter
    {
        get => _schema;
        set
        {
            if (_schema == value) return;
            _schema = value;
            Reset();
            Status = "A séma megváltozott. Indíts új keresést.";
            OnPropertyChanged();
        }
    }
    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasStatus));
        }
    }
    public bool HasStatus => !string.IsNullOrWhiteSpace(Status);
    public IReadOnlyList<RoutineOptimizationItemViewModel> Items { get; private set; } = [];
    public IReadOnlyList<RoutineOptimizationSkip> Skipped { get; private set; } = [];
    public bool HasSelectedItem => SelectedItem is not null;
    public RoutineOptimizationItemViewModel? SelectedItem
    {
        get => _selected;
        set
        {
            _selected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedItem));
        }
    }

    /// <summary>Másik kapcsolat esetén új munkamenetet kér, hogy a tesztek és mentések ne keveredjenek adatbázisok között.</summary>
    public void RefreshConnection()
    {
        if (_sourceVersion != _sourceSession.Version)
        {
            _sourceVersion = _sourceSession.Version;
            Reset();
            Status = "A forráskapcsolat megváltozott. Töltsd be újra a rutinokat.";
        }
        OnPropertyChanged(nameof(SourceSummary));
        RefreshAvailability();
    }

    /// <summary>A keresési és vizsgálati állapotot üríti, verzióváltással érvénytelenítve a folyamatban lévő eredményeket.</summary>
    public void Reset()
    {
        _revision++;
        _hasReviewed = false;
        Cancel();
        Items = [];
        Candidates = [];
        ShowStage(0);
        OnPropertyChanged(nameof(Candidates));
        Skipped = [];
        SelectedItem = null;
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(Skipped));
        Status = "Keress rutinokat, majd jelöld ki a vizsgálandókat.";
        RefreshAvailability();
    }
    /// <summary>Megszakítást kér az aktuális előkészítési, tesztelési vagy mentési művelettől.</summary>
    public void Cancel()
    {
        if (_operation is null) return;
        _operation.Cancel();
        Status = "A folyamat megszakítása…";
    }
    /// <summary>Rögzíti a munkamenet és a kapcsolat verzióját; a visszaadott feltétel védi az aszinkron publikálást.</summary>
    private CancellationTokenSource BeginOperation(out Func<bool> isCurrent)
    {
        long revision = _revision, sourceVersion = _sourceSession.Version;
        isCurrent = () => revision == _revision && sourceVersion == _sourceSession.Version;
        return _operation = new CancellationTokenSource();
    }
    /// <summary>Csak a saját műveletét zárja le, majd újraszámolja a kapcsolat és a gombok állapotát.</summary>
    private void EndOperation(CancellationTokenSource cancellation)
    {
        if (_operation == cancellation) _operation = null;
        RefreshConnection();
    }
    private static string Describe(DatabaseConnectionOptions options) => $"{options.Database} · {options.Host}:{options.Port} · {options.Username}";
    /// <summary>A közös foglaltságot és az egyes rutinok állapotát továbbítja a műveleti gombokhoz.</summary>
    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsApplying));
        OnPropertyChanged(nameof(CanScan));
        OnPropertyChanged(nameof(CanPrepareSelected));
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(CanOpenReview));
        OnPropertyChanged(nameof(CanOpenSummary));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(HasReports));
        foreach (var item in Items)
            item.RefreshAvailability(CanScan);
        OnPropertyChanged(nameof(CanSaveSelected));
        OnPropertyChanged(nameof(SaveSummary));
    }
    /// <summary>A rutin tervéhez beköti a tesztelés, mintakeresés, tervmegnyitás és bemenetváltozás visszahívásait.</summary>
    private RoutineOptimizationItemViewModel CreateItem(RoutineOptimizationPlan plan)
        => new(plan, TestItemAsync, () =>
        {
            Cancel();
            RefreshAvailability();
        }, OpenPlansAsync, SuggestTestCasesAsync);

    /// <summary>A kijelölt teszteredményhez tartozó tervpárt kéri a fő munkaterülettől; új SQL-t nem futtat.</summary>
    private async Task OpenPlansAsync(RoutineOptimizationItemViewModel item, RoutineCaseTestReport result)
    {
        RefreshConnection();
        if (!CanScan || !Items.Contains(item) || item.Report is null || !item.Report.Cases.Contains(result) || result.Execution is null) return;
        var change = item.Changes.FirstOrDefault(change => change.Number == result.SqlNumber);
        if (change is null || PlansRequested is null) return;
        try
        {
            await PlansRequested(change, result);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.Plans", ex);
            if (Items.Contains(item) && item.Report?.Cases.Contains(result) == true)
                Status = item.Status = ex is FormatException or ArgumentException or InvalidOperationException ? ex.Message
                    : "A mért tervek megnyitása nem sikerült. Indíts új mérést.";
        }
    }

    /// <summary>Az egyedi rutinböngészőből érkező forrást a tömeges folyamattal azonos vizsgálati modellbe készíti elő.</summary>
    public async Task LoadSelectedAsync(RoutineSource source)
    {
        RefreshConnection();
        if (!CanScan) return;
        Reset();
        var (options, password) = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        Status = "A rutin SQL-módosításainak előkészítése…";
        RefreshAvailability();
        try
        {
            var plan = await _service.PrepareAsync(source, options, password, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!isCurrent()) return;
            var item = CreateItem(plan);
            Items = [item];
            SelectedItem = item;
            ShowStage(1);
            Status = plan.HasChanges ? "A javaslat elkészült. A kiemelt SELECT-eket a kijelölt adatbázison ellenőrizheted és mérheted."
                : "A jelenlegi szabályok nem találtak átírható SQL-t ebben a rutinban.";
            OnPropertyChanged(nameof(Items));
        }
        catch (OperationCanceledException)
        {
            if (isCurrent()) Status = "A rutin előkészítése megszakadt.";
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
        {
            if (isCurrent())
            {
                Skipped = [new(source.Routine.Signature, ex.Message)];
                Status = ex.Message;
                OnPropertyChanged(nameof(Skipped));
            }
        }
        finally
        {
            EndOperation(cancellation);
        }
    }

    /// <summary>Csak a rutinok katalógusadatait keresi; a teljes definíciók feldolgozása a következő lépés.</summary>
    public async Task ScanAsync()
    {
        RefreshConnection();
        if (!CanScan) return;
        Reset();
        var (options, password) = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        Status = "Rutinok keresése…";
        RefreshAvailability();
        try
        {
            var routines = await _catalog.SearchAsync(options, password, NameFilter.Trim(), SchemaFilter.Trim(), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!isCurrent()) return;
            Candidates = routines.Take(PostgreSqlRoutineCatalogService.ResultLimit)
                .Select(routine => new RoutineSelectionViewModel(routine, () => CanScan, SelectionChanged)).ToArray();
            OnPropertyChanged(nameof(Candidates));
            Status = routines.Count > PostgreSqlRoutineCatalogService.ResultLimit
                ? $"Az első {PostgreSqlRoutineCatalogService.ResultLimit} találat látható. Szűkítsd a keresést névvel vagy sémával."
                : $"{Candidates.Count} rutin. Jelöld ki a vizsgálandókat.";
        }
        catch (OperationCanceledException) { if (isCurrent()) Status = "A keresés megszakadt."; }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.Search", ex);
            if (isCurrent()) Status = "A rutinok betöltése nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat.";
        }
        finally { EndOperation(cancellation); }
    }

    /// <summary>Megváltozott kijelöléshez nem őrzi meg a korábbi rutinok tesztjeit és mentési jogosultságát.</summary>
    private void SelectionChanged()
    {
        if (Items.Count > 0 || Skipped.Count > 0)
        {
            Items = [];
            Skipped = [];
            SelectedItem = null;
            _hasReviewed = false;
            ShowStage(0);
            OnPropertyChanged(nameof(Items));
            OnPropertyChanged(nameof(Skipped));
            Status = "A kijelölés megváltozott. Készítsd elő a kijelölt rutinokat.";
        }
        RefreshAvailability();
    }

    /// <summary>Csak a kijelölt rutinok definícióját tölti be; a használható terveket és kihagyási okokat külön gyűjti.</summary>
    public async Task PrepareSelectedAsync()
    {
        RefreshConnection();
        if (!CanPrepareSelected) return;
        var selected = Candidates.Where(item => item.IsSelected).ToArray();
        _hasReviewed = false;
        Items = [];
        Skipped = [];
        SelectedItem = null;
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(Skipped));
        var (options, password) = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        RefreshAvailability();
        var prepared = new List<RoutineOptimizationItemViewModel>();
        var skipped = new List<RoutineOptimizationSkip>();
        try
        {
            foreach (var candidate in selected)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                Status = $"{prepared.Count + skipped.Count + 1}/{selected.Length} · {candidate.Title}: előkészítés…";
                try
                {
                    var definition = await _catalog.GetDefinitionAsync(options, password, candidate.Routine, cancellation.Token);
                    if (definition is null) throw new InvalidOperationException("A rutin megváltozott vagy megszűnt. Indíts új keresést.");
                    var plan = await Task.Run(() => _service.PrepareAsync(new(candidate.Routine, definition), options, password, cancellation.Token), cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!isCurrent()) return;
                    if (!plan.HasChanges || !plan.CanTest)
                        skipped.Add(new(candidate.Routine.Signature, !plan.HasChanges ? "Nincs alkalmazható átírás." : plan.TestBlockReason));
                    else prepared.Add(CreateItem(plan));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    DiagnosticLog.Default.Write("RoutineWorkspace.Prepare", ex);
                    skipped.Add(new(candidate.Routine.Signature, ex is FormatException or ArgumentException or InvalidOperationException ? ex.Message : "A rutin előkészítése nem sikerült."));
                }
            }
            if (isCurrent()) Status = $"{prepared.Count} rutin előkészítve; {skipped.Count} kihagyva. A vizsgálat külön indítható.";
        }
        catch (OperationCanceledException) { if (isCurrent()) Status = "Az előkészítés megszakadt. Az elkészült javaslatok megmaradtak."; }
        finally
        {
            if (isCurrent())
            {
                Items = prepared.ToArray();
                Skipped = skipped.ToArray();
                SelectedItem = Items.FirstOrDefault();
                OnPropertyChanged(nameof(Items));
                OnPropertyChanged(nameof(Skipped));
                ShowStage(Items.Count > 0 ? 1 : Skipped.Count > 0 ? 2 : 0);
            }
            EndOperation(cancellation);
        }
    }

    /// <summary>Egy rutinhoz indít mintakeresést, közös megszakítással és állapotjelzéssel.</summary>
    public async Task SuggestTestCasesAsync(RoutineOptimizationItemViewModel item)
    {
        RefreshConnection();
        if (!CanScan || !Items.Contains(item) || !item.CanSuggestTestCases) return;
        var source = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        RefreshAvailability();
        try
        {
            await SuggestItemAsync(item, source.Options, source.Password, isCurrent, cancellation.Token);
            if (isCurrent()) Status = item.Status;
        }
        catch (OperationCanceledException) { if (isCurrent()) item.Status = "A tesztértékek keresése megszakadt. A megadott értékek megmaradtak."; }
        finally { EndOperation(cancellation); }
    }

    /// <summary>Az aktuális értékekből kér jelölt tesztesetet; közben módosult bemenet esetén elveti a választ.</summary>
    private async Task SuggestItemAsync(RoutineOptimizationItemViewModel item, DatabaseConnectionOptions options, string password, Func<bool> isCurrent, CancellationToken token, RoutineTestCaseViewModel? targetCase = null)
    {
        long revision = item.Revision;
        bool IsCurrent() => isCurrent() && Items.Contains(item) && item.Revision == revision && (targetCase is null || item.Cases.Contains(targetCase));
        item.IsSuggestingTestCases = true;
        try
        {
            var arguments = (targetCase ?? item.Cases.FirstOrDefault())?.Parameters.Select(parameter => parameter.SqlValue).ToArray() ?? [];
            RoutineTestValueSuggestions suggestions;
            using (var progress = new OperationProgress<string>(message => { if (IsCurrent() && !token.IsCancellationRequested && item.IsSuggestingTestCases) item.Status = message; }))
                suggestions = await _service.SuggestTestCasesAsync(item.Plan, arguments, options, password, progress, token, preserveExisting: targetCase is not null);
            token.ThrowIfCancellationRequested();
            if (!IsCurrent()) return;
            ApplySuggestions(item, suggestions, targetCase);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.TestValues", ex);
            if (IsCurrent()) item.Status = ex is ArgumentException or FormatException or InvalidOperationException ? ex.Message : "A tesztértékek keresése nem sikerült.";
        }
        finally { item.IsSuggestingTestCases = false; }
    }

    /// <summary>A hiányzó értékeket pótolja vagy egy új esetet ad hozzá; meglévő kézi értéket nem ír felül.</summary>
    private void ApplySuggestions(RoutineOptimizationItemViewModel item, RoutineTestValueSuggestions suggestions, RoutineTestCaseViewModel? targetCase)
    {
        if (suggestions.Cases.Count == 0)
        {
            item.Status = suggestions.Message;
            return;
        }
        bool applied;
        if (targetCase is not null)
        {
            applied = item.TryFillMissingValues(targetCase, suggestions.Cases[0]);
            if (!applied)
            {
                item.Status = "A megadott értékek megtartásával nem sikerült pótolni a hiányokat. Töltsd ki a hiányzó mezőket, vagy kérj külön új tesztesetet.";
                return;
            }
        }
        else applied = item.TryAddSuggestedCase(suggestions.Cases);
        RefreshAvailability();
        item.Status = suggestions.Message;
        if (!applied) item.Status = "A javasolt értékek már szerepelnek a tesztesetek között.";
        if (!item.InputsReady) item.Status = "A hiányzó tesztértékeket töltsd ki, vagy töröld a hiányos esetet.";
    }

    public Task ReviewAsync() => TestItemsAsync(null);
    public Task TestItemAsync(RoutineOptimizationItemViewModel item) => TestItemsAsync(item);
    /// <summary>Sorban pótolja a hiányokat és méri a tesztelhető rutinokat; egy hibás rutin nem állítja meg a többit.</summary>
    private async Task TestItemsAsync(RoutineOptimizationItemViewModel? selected)
    {
        RefreshConnection();
        if (!CanReview) return;
        var items = selected is null
            ? Items.Where(item => item.Plan.CanTest && item.Plan.HasChanges && !item.IsFinished).ToArray()
            : Items.Contains(selected) && selected.CanTest ? [selected] : [];
        if (items.Length == 0) return;
        int incomplete = 0;
        var source = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        RefreshAvailability();
        int completed = 0, saveable = 0, failed = 0;
        _hasReviewed = true;
        try
        {
            for (int itemIndex = 0; itemIndex < items.Length; itemIndex++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (!isCurrent()) return;
                var item = items[itemIndex];
                Status = $"{itemIndex + 1}/{items.Length} · {item.ListTitle}: vizsgálat…";
                string? suggestionFailure = null;
                foreach (var testCase in item.Cases.Where(test => test.Parameters.Any(p => string.IsNullOrWhiteSpace(p.SqlValue))).ToArray())
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!isCurrent()) return;
                    await SuggestItemAsync(item, source.Options, source.Password, isCurrent, cancellation.Token, testCase);
                    if (testCase.Parameters.Any(p => string.IsNullOrWhiteSpace(p.SqlValue))) suggestionFailure ??= item.Status;
                }
                if (suggestionFailure is not null) item.Status = suggestionFailure;
                cancellation.Token.ThrowIfCancellationRequested();
                if (!isCurrent()) return;
                if (!item.InputsReady)
                {
                    incomplete++;
                    continue;
                }
                var outcome = await TestOneAsync(item, source.Options, source.Password, isCurrent, cancellation);
                if (outcome == TestOutcome.Stale) return;
                if (outcome != TestOutcome.Failed) completed++;
                if (outcome == TestOutcome.Saveable) saveable++;
                else failed++;
            }
            if (isCurrent())
            {
                Status = $"{completed} rutin SELECT-jeinek vizsgálata befejeződött; {saveable} rutin menthető; {failed} rutinnál az ellenőrzés vagy mérés nem adott menthető eredményt.";
                ShowStage(2);
                if (incomplete > 0) Status += $" {incomplete} rutin hiányos tesztesetek miatt kimaradt; töltsd ki vagy töröld ezeket az eseteket.";
            }
        }
        catch (OperationCanceledException)
        {
            if (isCurrent()) Status = "A tesztelés megszakadt. Az elkészült eredmények megmaradtak.";
        }
        finally
        {
            EndOperation(cancellation);
        }
    }

    private enum TestOutcome { Saveable, Unsaveable, Failed, Stale }

    /// <summary>Rögzített tesztesetekkel mér, majd ellenőrzi, hogy a riport valóban ehhez a definícióhoz és bemenethez tartozik.</summary>
    private async Task<TestOutcome> TestOneAsync(RoutineOptimizationItemViewModel item, DatabaseConnectionOptions options,
        string password, Func<bool> isCurrent, CancellationTokenSource cancellation)
    {
        long itemRevision = item.Revision;
        var cases = item.SnapshotCases();
        int pairs = RewriteMeasurementPolicy.DefaultPairs;
        item.InvalidateReport("A SELECT-ek ellenőrzése és mérése folyamatban…");
        item.IsTesting = true;

        try
        {
            RoutineTestReport report;
            using (var progress = new OperationProgress<string>(message =>
            {
                if (ReferenceEquals(_operation, cancellation) && item.IsTesting && isCurrent()
                    && item.Revision == itemRevision && !cancellation.IsCancellationRequested)
                    item.Status = message;
            }))
                report = await _service.TestAsync(item.Plan, cases, pairs, options, password, progress, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!isCurrent() || item.Revision != itemRevision) return TestOutcome.Stale;
            var expected = new RoutineTestRequest(item.Plan.Source.Routine, item.Plan.Source.Definition, item.Plan.ReplacementDefinition, cases, pairs).Fingerprint;
            if (report.RequestFingerprint != expected) throw new InvalidOperationException("A teszteredmény nem ehhez a rutinverzióhoz és tesztesethez tartozik.");
            item.Report = report;
            item.Status = report.Message;
            return report.CanApply ? TestOutcome.Saveable : TestOutcome.Unsaveable;
        }
        catch (OperationCanceledException)
        {
            item.Status = "A SELECT-ek ellenőrzése és mérése megszakadt.";
            throw;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.Test", ex);
            item.Status = ex is InvalidOperationException or ArgumentException or FormatException ? ex.Message : "A SELECT-ek mérése nem sikerült. Ellenőrizd a kapcsolatot és a megadott értékeket.";
            return TestOutcome.Failed;
        }
        finally
        {
            item.IsTesting = false;
        }
    }

    /// <summary>A kattintáskor kijelölt, igazolt riportú rutinokat menti sorban, rutinonként külön eredménnyel.</summary>
    public async Task SaveSelectedAsync()
    {
        RefreshConnection();
        if (!CanScan) return;
        var items = Items.Where(item => item.IsSelectedForSave && item.CanSaveVerified)
            .Select(item => (Item: item, Report: item.Report!, Revision: item.Revision)).ToArray();
        if (items.Length == 0) return;
        int skipped = 0;
        var source = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        _isApplying = true;
        RefreshAvailability();
        int saved = 0, failed = 0, uncertain = 0, interrupted = 0, handled = 0;
        try
        {
            foreach (var entry in items)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (!isCurrent()) return;
                var item = entry.Item;
                // A munkamenet alatt a gombok tiltottak; a kattintáskor rögzített bizonyítékot ellenőrizzük újra.
                if (!Items.Contains(item) || item.IsFinished || item.Revision != entry.Revision || !ReferenceEquals(item.Report, entry.Report))
                {
                    skipped++;
                    handled++;
                    continue;
                }
                Status = $"{handled + 1}/{items.Length} · {item.ListTitle}: mentés…";
                var outcome = await SaveOneAsync(item, entry.Report, source.Options, source.Password, cancellation.Token);
                handled++;
                switch (outcome)
                {
                    case SaveOutcome.Saved: saved++; break;
                    case SaveOutcome.Uncertain: uncertain++; break;
                    case SaveOutcome.Failed: failed++; break;
                    case SaveOutcome.Interrupted: interrupted++; break;
                }
                cancellation.Token.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            _isApplying = false;
            if (_operation == cancellation) _operation = null;
            if (isCurrent())
            {
                Status = $"{saved} rutin mentve; {failed} mentés nem sikerült; {uncertain} mentés kimenetele bizonytalan; {skipped} rutin kimaradt.";
                if (cancellation.IsCancellationRequested)
                    Status = $"A mentés megszakadt. {Status} {interrupted} mentés megszakadt; {items.Length - handled} mentés nem indult el.";
            }
            RefreshConnection();
        }
    }
    private enum SaveOutcome { Saved, Uncertain, Failed, Interrupted }

    /// <summary>Egy mentést külön időkerettel futtat; megkülönbözteti a biztos sikert, hibát, megszakítást és bizonytalan COMMIT-ot.</summary>
    private async Task<SaveOutcome> SaveOneAsync(RoutineOptimizationItemViewModel item, RoutineTestReport report,
        DatabaseConnectionOptions options, string password, CancellationToken token)
    {
        var operationId = Guid.NewGuid();
        var elapsed = Stopwatch.StartNew();
        DiagnosticContext Context() => new(operationId, DiagnosticPhase.SavingRoutine, elapsed.ElapsedMilliseconds, ApplyTimeout.TotalMilliseconds);
        using var itemCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        itemCancellation.CancelAfter(ApplyTimeout);
        item.IsApplying = true;
        item.Status = "A rutin módosításának mentése folyamatban…";
        try
        {
            await _service.ApplyAsync(item.Plan, report, options, password, itemCancellation.Token);
            // A sikeres COMMIT visszaigazolását egy később érkező megszakítás sem változtatja meg.
            item.IsApplied = true;
            item.Status = "Mentve";
            return SaveOutcome.Saved;
        }
        catch (RoutineCommitUncertainException ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.ApplyUncertain", ex, Context());
            item.MarkFinished();
            item.Status = ex.Message;
            return SaveOutcome.Uncertain;
        }
        catch (OperationCanceledException)
        {
            item.InvalidateReport(token.IsCancellationRequested
                ? "A mentés megszakadt. A módosítás nem lett véglegesítve. Újabb mentés előtt indíts új tesztet."
                : "A mentés túllépte az időkorlátot. Újabb mentés előtt indíts új tesztet.");
            return token.IsCancellationRequested ? SaveOutcome.Interrupted : SaveOutcome.Failed;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.Apply", ex, Context());
            item.InvalidateReport(ex is InvalidOperationException ? ex.Message : "A mentés nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat.");
            return SaveOutcome.Failed;
        }
        finally
        {
            item.IsApplying = false;
        }
    }
}
