using System.Collections.ObjectModel;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Egy vagy több rutin SELECT-jeinek közös előkészítési, mérési és mentési munkamenete.</summary>
public sealed class RoutineBatchViewModel : ViewModelBase
{
    private readonly IRoutineScanCatalogService _catalog;
    private readonly DatabaseSession _sourceSession;
    private readonly IRoutineOptimizationService _service;
    private CancellationTokenSource? _operation;
    private long _sourceVersion, _revision;
    private string _schema = "", _status = "Válassz rutint, vagy gyűjtsd össze a séma átírható rutinjait.";
    private bool _quickMeasurement, _isApplying, _addingSuggestedCases;
    private RoutineOptimizationItemViewModel? _selected;

    public RoutineBatchViewModel(IRoutineScanCatalogService catalog, DatabaseSession sourceSession, IRoutineOptimizationService service)
    {
        _catalog = catalog; _sourceSession = sourceSession; _service = service;
        _sourceVersion = sourceSession.Version;
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        TestAllCommand = new AsyncRelayCommand(TestAllAsync);
        SuggestAllTestCasesCommand = new AsyncRelayCommand(SuggestAllTestCasesAsync);
        CancelCommand = new AsyncRelayCommand(() => { Cancel(); return Task.CompletedTask; });
    }

    public Func<RoutineSqlChange, RoutineCaseTestReport, Task>? PlansRequested { get; set; }
    public ICommand ScanCommand { get; }
    public ICommand TestAllCommand { get; }
    public ICommand SuggestAllTestCasesCommand { get; }
    public ICommand CancelCommand { get; }
    public bool IsBusy => _operation is not null;
    public bool IsApplying => _isApplying;
    public bool CanScan => !IsBusy && _sourceSession.HasConfiguration;
    public bool CanTestAll => CanScan && Items.Any(item => item.InputsReady && item.Plan.CanTest && item.Plan.HasChanges && !item.IsFinished);
    public bool CanSuggestAllTestCases => CanScan && Items.Any(item => item.CanSuggestTestCases);
    public bool HasReports => Items.Any(item => item.Report is not null);
    public string SourceSummary => !_sourceSession.HasConfiguration ? "Nincs forráskapcsolat." : Describe(_sourceSession.GetConnectionDetails().Options);
    public bool QuickMeasurement
    {
        get => _quickMeasurement;
        set { if (_quickMeasurement == value || IsBusy) return; _quickMeasurement = value; InvalidateReports("A mérési körök száma megváltozott. Indíts új tesztet."); OnPropertyChanged(); }
    }
    public int MeasurementPairs => QuickMeasurement ? 3 : 5;
    public string SchemaFilter
    {
        get => _schema;
        set { if (_schema == value) return; _schema = value; Reset(); Status = "A séma megváltozott. Indíts új keresést."; OnPropertyChanged(); }
    }
    public string Status { get => _status; private set { _status = value; OnPropertyChanged(); } }
    public IReadOnlyList<RoutineOptimizationItemViewModel> Items { get; private set; } = [];
    public IReadOnlyList<RoutineOptimizationSkip> Skipped { get; private set; } = [];
    public RoutineOptimizationItemViewModel? SelectedItem { get => _selected; set { _selected = value; OnPropertyChanged(); } }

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

    public void Reset()
    {
        _revision++; Cancel(); Items = []; Skipped = []; SelectedItem = null;
        OnPropertyChanged(nameof(Items)); OnPropertyChanged(nameof(Skipped));
        Status = "Válassz rutint, vagy gyűjtsd össze a séma átírható rutinjait.";
        RefreshAvailability();
    }
    public void Cancel() { if (_operation is null) return; _operation.Cancel(); Status = "A folyamat megszakítása…"; }
    private void InvalidateReports(string message)
    {
        foreach (var item in Items) item.InvalidateReport(message);
        RefreshAvailability();
    }
    private static string Describe(DatabaseConnectionOptions options) => $"{options.Database} · {options.Host}:{options.Port} · {options.Username}";
    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(IsBusy)); OnPropertyChanged(nameof(IsApplying)); OnPropertyChanged(nameof(CanScan));
        OnPropertyChanged(nameof(CanTestAll)); OnPropertyChanged(nameof(HasReports));
        foreach (var item in Items)
            item.RefreshAvailability(!IsBusy && _sourceSession.HasConfiguration, MeasurementPairs);
        OnPropertyChanged(nameof(CanSuggestAllTestCases));
    }
    private RoutineOptimizationItemViewModel CreateItem(RoutineOptimizationPlan plan)
        => new(plan, TestItemAsync, ApplyItemAsync, () => { if (!_addingSuggestedCases) Cancel(); RefreshAvailability(); }, OpenPlansAsync, SuggestTestCasesAsync);

    private async Task OpenPlansAsync(RoutineOptimizationItemViewModel item, RoutineCaseTestReport result)
    {
        RefreshConnection();
        if (IsBusy || !Items.Contains(item) || item.Report is null || !item.Report.Cases.Contains(result) || result.Execution is null) return;
        var change = item.Changes.FirstOrDefault(change => change.Number == result.SqlNumber);
        if (change is null || PlansRequested is null) return;
        try { await PlansRequested(change, result); }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.Plans", ex);
            if (Items.Contains(item) && item.Report?.Cases.Contains(result) == true)
                Status = item.Status = ex is FormatException or ArgumentException or InvalidOperationException ? ex.Message
                    : "A mért tervek megnyitása nem sikerült. Indíts új mérést.";
        }
    }

    public Task LoadSelectedAsync(RoutineSource source, IReadOnlyList<string> values)
    {
        RefreshConnection();
        if (IsBusy) return Task.CompletedTask;
        Reset();
        try
        {
            var plan = _service.Prepare(source);
            var item = CreateItem(plan);
            Items = [item]; SelectedItem = item;
            for (int i = 0; i < Math.Min(values.Count, item.Cases[0].Parameters.Count); i++) item.Cases[0].Parameters[i].SqlValue = values[i];
            Status = plan.HasChanges ? "A javaslat elkészült. A kiemelt SELECT-eket a kijelölt adatbázison ellenőrizheted és mérheted."
                : "A jelenlegi szabályok nem találtak átírható SQL-t ebben a rutinban.";
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
        {
            Skipped = [new(source.Routine.Signature, ex.Message)]; Status = ex.Message;
        }
        OnPropertyChanged(nameof(Items)); OnPropertyChanged(nameof(Skipped)); RefreshAvailability();
        return Task.CompletedTask;
    }

    public async Task ScanAsync()
    {
        RefreshConnection(); if (!CanScan) return;
        Reset();
        long revision = _revision, sourceVersion = _sourceSession.Version;
        var (options, password) = _sourceSession.GetConnectionDetails();
        using var cancellation = new CancellationTokenSource(); _operation = cancellation;
        Status = "A rutinok betöltése és az SQL-módosítások előkészítése…"; RefreshAvailability();
        bool IsCurrent() => revision == _revision && sourceVersion == _sourceSession.Version;
        try
        {
            var sources = await _catalog.ListAllAsync(options, password, SchemaFilter.Trim(), cancellation.Token);
            var prepared = new List<RoutineOptimizationPlan>(); var skipped = new List<RoutineOptimizationSkip>();
            foreach (var source in sources)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                try
                {
                    var plan = _service.Prepare(source);
                    if (plan.HasChanges && plan.CanTest) prepared.Add(plan);
                    else if (plan.HasChanges) skipped.Add(new(source.Routine.Signature, plan.TestBlockReason));
                    else skipped.Add(new(source.Routine.Signature, string.Join(" ", plan.Notices.DefaultIfEmpty("Nincs alkalmazható átírás."))));
                }
                catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException) { skipped.Add(new(source.Routine.Signature, ex.Message)); }
            }
            cancellation.Token.ThrowIfCancellationRequested(); if (!IsCurrent()) return;
            Items = prepared.Select(CreateItem).ToArray(); Skipped = skipped; SelectedItem = Items.FirstOrDefault();
            OnPropertyChanged(nameof(Items)); OnPropertyChanged(nameof(Skipped));
            Status = $"{sources.Count} rutinból {Items.Count} átírható és önálló SELECT-ekkel vizsgálható; {Skipped.Count} kihagyás. A tesztelés külön indítható.";
        }
        catch (OperationCanceledException) { if (IsCurrent()) Status = "A rutinok összegyűjtése megszakadt."; }
        catch (Exception ex) { DiagnosticLog.Default.Write("RoutineWorkspace.Scan", ex); if (IsCurrent()) Status = "A rutinok betöltése nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat."; }
        finally { if (_operation == cancellation) _operation = null; RefreshConnection(); }
    }

    public Task SuggestTestCasesAsync(RoutineOptimizationItemViewModel item) => SuggestTestCasesForItemsAsync(item);
    public Task SuggestAllTestCasesAsync() => SuggestTestCasesForItemsAsync(null);

    private async Task SuggestTestCasesForItemsAsync(RoutineOptimizationItemViewModel? selected)
    {
        RefreshConnection();
        if (IsBusy || !_sourceSession.HasConfiguration) return;
        var items = selected is null ? Items.Where(item => item.CanSuggestTestCases).ToArray()
            : Items.Contains(selected) && selected.CanSuggestTestCases ? [selected] : [];
        if (items.Length == 0) return;
        long revision = _revision, sourceVersion = _sourceSession.Version;
        var source = _sourceSession.GetConnectionDetails();
        using var cancellation = new CancellationTokenSource(); _operation = cancellation;
        RefreshAvailability();
        bool IsCurrent() => revision == _revision && sourceVersion == _sourceSession.Version;
        int completed = 0, addedTotal = 0, withoutNewCases = 0, failed = 0;
        try
        {
            foreach (var item in items)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (!IsCurrent()) return;
                long itemRevision = item.Revision;
                var arguments = item.Cases.FirstOrDefault()?.Parameters.Select(parameter => parameter.SqlValue).ToArray() ?? [];
                item.IsSuggestingTestCases = true;
                string prefix = selected is null ? $"{completed + 1}/{items.Length} · {item.Title}: " : "";
                Status = prefix + (item.Status = "Találatot adó tesztértékek keresése az adatbázisban…");
                bool ItemIsCurrent() => IsCurrent() && Items.Contains(item) && item.Revision == itemRevision;
                var progressGate = new object();
                bool acceptingProgress = true;
                void StopProgress() { lock (progressGate) acceptingProgress = false; }
                var progress = new Progress<string>(message =>
                {
                    lock (progressGate)
                        if (acceptingProgress && ReferenceEquals(_operation, cancellation) && item.IsSuggestingTestCases && ItemIsCurrent() && !cancellation.IsCancellationRequested)
                            Status = prefix + (item.Status = message);
                });
                try
                {
                    var suggestions = await _service.SuggestTestCasesAsync(item.Plan, arguments, source.Options, source.Password, progress, cancellation.Token);
                    // A sorban álló állapotjelzéseket még a végső üzenet előtt lezárjuk; másik szálról sem írhatják azt felül.
                    StopProgress();
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!ItemIsCurrent()) return;
                    int added;
                    // A saját javaslataink beillesztése nem felhasználói szerkesztés: nem szakíthatja meg a következő rutin keresését.
                    _addingSuggestedCases = true;
                    try { added = item.AddSuggestedCases(suggestions.Cases); }
                    finally { _addingSuggestedCases = false; }
                    addedTotal += added;
                    if (added == 0) withoutNewCases++;
                    string outcome = added > 0
                        ? $"{added} adatból javasolt tesztesetet hozzáadtunk. Ellenőrizd az értékeket, majd indítsd a SELECT-ek mérését."
                        : suggestions.Cases.Count > 0 ? "A talált értékek már szerepelnek a tesztesetek között. Próbálj más értéket, vagy módosítsd a keresés alapjául szolgáló első esetet."
                        : suggestions.Message;
                    if (added > 0 && !item.InputsReady) outcome += " A korábbi hiányos eseteket töltsd ki vagy töröld a mérés előtt.";
                    item.Status = string.IsNullOrWhiteSpace(outcome) ? "Nem találtunk találatot adó tesztértéket. Adj meg értékeket kézzel." : outcome;
                    Status = prefix + item.Status;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    StopProgress();
                    if (ItemIsCurrent()) item.Status = "A tesztértékek keresése megszakadt. A megadott értékek megmaradtak.";
                    throw;
                }
                catch (Exception ex)
                {
                    StopProgress();
                    DiagnosticLog.Default.Write("RoutineWorkspace.TestValues", ex);
                    if (!ItemIsCurrent()) return;
                    item.Status = ex is ArgumentException or FormatException or InvalidOperationException ? ex.Message
                        : "A tesztértékek keresése nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat.";
                    Status = prefix + item.Status;
                    failed++;
                }
                finally { StopProgress(); item.IsSuggestingTestCases = false; }
                completed++;
            }
            if (selected is null && IsCurrent())
                Status = $"{completed} rutin keresése befejeződött: {addedTotal} új teszteset; {withoutNewCases} rutinnál nincs új eset; {failed} keresés nem sikerült. " +
                    "Az egyes rutinoknál látható az eredmény. A mérés külön indítható.";
        }
        catch (OperationCanceledException)
        {
            if (IsCurrent()) Status = selected is null
                ? $"A tesztértékek keresése megszakadt. {completed} rutin feldolgozása és {addedTotal} új teszteset megmaradt."
                : "A tesztértékek keresése megszakadt. A megadott értékek megmaradtak.";
        }
        finally
        {
            if (_operation == cancellation) _operation = null;
            RefreshConnection();
        }
    }

    public Task TestAllAsync() => TestItemsAsync(null);
    public Task TestItemAsync(RoutineOptimizationItemViewModel item) => TestItemsAsync(item);
    private async Task TestItemsAsync(RoutineOptimizationItemViewModel? selected)
    {
        RefreshConnection(); if (!CanTestAll) return;
        var items = selected is null ? Items.Where(item => item.CanTest).ToArray() : Items.Contains(selected) && selected.CanTest ? [selected] : [];
        if (items.Length == 0) return;
        int incomplete = selected is null ? Items.Count(item => !item.IsFinished && item.Plan.CanTest && item.Plan.HasChanges && !item.InputsReady) : 0;
        long revision = _revision, sourceVersion = _sourceSession.Version;
        var source = _sourceSession.GetConnectionDetails();
        using var cancellation = new CancellationTokenSource(); _operation = cancellation; RefreshAvailability();
        bool IsCurrent() => revision == _revision && sourceVersion == _sourceSession.Version;
        int completed = 0, failed = 0;
        try
        {
            foreach (var item in items)
            {
                cancellation.Token.ThrowIfCancellationRequested(); if (!IsCurrent()) return;
                long itemRevision = item.Revision;
                var cases = item.SnapshotCases(); int pairs = MeasurementPairs;
                item.InvalidateReport("A SELECT-ek ellenőrzése és mérése folyamatban…"); item.IsTesting = true;
                Status = "SELECT-ek ellenőrzése: " + item.Title;
                var progress = new Progress<string>(message =>
                {
                    if (ReferenceEquals(_operation, cancellation) && item.IsTesting && IsCurrent()
                        && item.Revision == itemRevision && !cancellation.IsCancellationRequested)
                        item.Status = message;
                });
                try
                {
                    var report = await _service.TestAsync(item.Plan, cases, pairs, source.Options, source.Password, progress, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested(); if (!IsCurrent() || item.Revision != itemRevision) return;
                    var expected = new RoutineTestRequest(item.Plan.Source.Routine, item.Plan.Source.Definition, item.Plan.ReplacementDefinition, cases, pairs).Fingerprint;
                    if (report.RequestFingerprint != expected) throw new InvalidOperationException("A teszteredmény nem ehhez a rutinverzióhoz és tesztesethez tartozik.");
                    item.Report = report; item.Status = report.Message; completed++;
                }
                catch (OperationCanceledException) { item.Status = "A SELECT-ek ellenőrzése és mérése megszakadt."; throw; }
                catch (Exception ex) { DiagnosticLog.Default.Write("RoutineWorkspace.Test", ex); item.Status = ex is InvalidOperationException or ArgumentException or FormatException ? ex.Message : "A SELECT-ek mérése nem sikerült. Ellenőrizd a kapcsolatot és a megadott értékeket."; failed++; }
                finally { item.IsTesting = false; }
            }
            if (IsCurrent())
            {
                Status = $"{completed} rutin SELECT-jeinek vizsgálata befejeződött, {failed} nem sikerült. A rutinok mentése külön indítható.";
                if (incomplete > 0) Status += $" {incomplete} rutin hiányos tesztesetek miatt kimaradt; töltsd ki vagy töröld ezeket az eseteket.";
            }
        }
        catch (OperationCanceledException) { if (IsCurrent()) Status = "A tesztelés megszakadt. Az elkészült eredmények megmaradtak."; }
        finally { if (_operation == cancellation) _operation = null; RefreshConnection(); }
    }

    private async Task ApplyItemAsync(RoutineOptimizationItemViewModel item)
    {
        RefreshConnection();
        if (!Items.Contains(item) || !item.CanApply || item.Report is not { } report) return;
        var source = _sourceSession.GetConnectionDetails();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60)); _operation = cancellation; _isApplying = true; item.IsApplying = true;
        item.Status = "A rutin módosításának mentése folyamatban…"; Status = item.Status; RefreshAvailability();
        try
        {
            await _service.ApplyAsync(item.Plan, report, source.Options, source.Password, cancellation.Token);
            item.IsApplied = true; item.Status = "A rutin módosítását elmentettük (COMMIT). Újabb módosításhoz töltsd be újra a rutint.";
        }
        catch (RoutineCommitUncertainException ex) { item.MarkFinished(); item.Status = ex.Message; }
        catch (OperationCanceledException) { item.InvalidateReport("A mentés megszakadt. A módosítás nem lett véglegesítve. Újabb mentés előtt indíts új tesztet."); }
        catch (Exception ex) { DiagnosticLog.Default.Write("RoutineWorkspace.Apply", ex); item.Status = ex is InvalidOperationException ? ex.Message : "A mentés nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat."; item.InvalidateReport(item.Status); }
        finally
        {
            item.IsApplying = false; _isApplying = false;
            if (_operation == cancellation) _operation = null;
            string outcome = item.Status; RefreshConnection(); item.Status = outcome; Status = item.Title + " · " + Describe(source.Options) + ": " + outcome;
        }
    }
}

public sealed record RoutineOptimizationSkip(string Signature, string Reason);

public sealed class RoutineOptimizationItemViewModel : ViewModelBase
{
    private readonly Action _changed;
    private readonly Func<RoutineOptimizationItemViewModel, RoutineCaseTestReport, Task>? _openPlans;
    private bool _available, _isPreviewVisible, _isTesting, _isApplying, _isApplied, _finished, _isSuggestingTestCases;
    private int _pairs = 5;
    private RoutineTestReport? _report;
    private string _status;
    public RoutineOptimizationItemViewModel(RoutineOptimizationPlan plan, Func<RoutineOptimizationItemViewModel, Task> test,
        Func<RoutineOptimizationItemViewModel, Task> apply, Action changed,
        Func<RoutineOptimizationItemViewModel, RoutineCaseTestReport, Task>? openPlans = null,
        Func<RoutineOptimizationItemViewModel, Task>? suggestTestCases = null)
    {
        Plan = plan; _changed = changed; _openPlans = openPlans; _status = plan.HasChanges ? plan.CanTest ? "Add meg a tesztértékeket, majd indítsd a SELECT-ek ellenőrzését és mérését." : plan.TestBlockReason : "Nincs alkalmazható átírás.";
        TestCommand = new AsyncRelayCommand(() => test(this)); ApplyCommand = new AsyncRelayCommand(() => apply(this));
        PreviewCommand = new AsyncRelayCommand(() => { if (CanPreview) IsPreviewVisible = !IsPreviewVisible; return Task.CompletedTask; });
        AddCaseCommand = new AsyncRelayCommand(() => { if (CanAddCase) AddCase(); return Task.CompletedTask; });
        SuggestTestCasesCommand = new AsyncRelayCommand(() => CanSuggestTestCases ? suggestTestCases?.Invoke(this) ?? Task.CompletedTask : Task.CompletedTask);
        AddCase(false);
    }
    public RoutineOptimizationPlan Plan { get; }
    public string Title => Plan.Source.Routine.Signature;
    public string OriginalDefinition => Plan.Source.Definition;
    public string SuggestedDefinition => Plan.ReplacementDefinition;
    public string Notices => string.Join("\n", Plan.Notices);
    public IReadOnlyList<RoutineSqlChange> Changes => Plan.Changes;
    public IReadOnlyList<SqlRewriteExplanation> ChangeSummary => Changes.SelectMany(change => change.Suggestion.ExplanationSteps)
        .GroupBy(step => step.RuleId, StringComparer.Ordinal).Select(group => group.First() with { OccurrenceCount = group.Sum(step => step.OccurrenceCount) }).ToArray();
    public ObservableCollection<RoutineTestCaseViewModel> Cases { get; } = [];
    public ICommand TestCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand PreviewCommand { get; }
    public ICommand AddCaseCommand { get; }
    public ICommand SuggestTestCasesCommand { get; }
    public long Revision { get; private set; }
    public bool CanRemoveCases => Cases.Count > 1;
    public bool InputsReady => Cases.Count > 0 && Cases.All(test => test.Parameters.All(parameter => !string.IsNullOrWhiteSpace(parameter.SqlValue)));
    public bool IsFinished => _finished || IsApplied;
    public bool CanEdit => _available && !IsFinished;
    public bool CanAddCase => CanEdit && Cases.Count < 20;
    public bool CanSuggestTestCases => CanAddCase && Plan.CanTest && Plan.Parameters.Count > 0;
    public bool CanTest => CanEdit && Plan.CanTest && Plan.HasChanges && InputsReady;
    public bool CanPreview => _available && Plan.HasChanges;
    public string TestReadiness => IsApplied ? "A módosítás már mentve van. Új vizsgálathoz töltsd be újra a rutint."
        : _finished ? "A mentés kimenetelét ellenőrizd az adatbázisban, majd töltsd be újra a rutint."
        : !Plan.HasChanges ? "Nincs alkalmazható SQL-módosítás."
        : !Plan.CanTest ? Plan.TestBlockReason
        : IsSuggestingTestCases ? "Találatot adó tesztértékeket keresünk az adatbázisban."
        : !InputsReady ? "Hiányzó tesztérték: " + string.Join(", ", Cases.SelectMany(test => test.Parameters.Where(parameter => string.IsNullOrWhiteSpace(parameter.SqlValue)).Select(parameter => test.Name + " · " + parameter.Label)))
        : IsTesting ? "A SELECT-ek ellenőrzése és mérése folyamatban van."
        : "A külön futtatható SELECT-ek a megadott értékekkel mérhetők.";
    public bool CanApply => _available && !_finished && !IsApplied && IsPreviewVisible && Report?.CanApply == true &&
        Report.RequestFingerprint == new RoutineTestRequest(Plan.Source.Routine, OriginalDefinition, SuggestedDefinition, SnapshotCases(), _pairs).Fingerprint;
    public bool HasReport => Report is not null;
    public bool IsPreviewVisible { get => _isPreviewVisible; private set { _isPreviewVisible = value; OnPropertyChanged(); OnPropertyChanged(nameof(CanApply)); } }
    public bool IsSuggestingTestCases { get => _isSuggestingTestCases; internal set { _isSuggestingTestCases = value; OnPropertyChanged(); OnPropertyChanged(nameof(TestReadiness)); } }
    public bool IsTesting { get => _isTesting; internal set { _isTesting = value; OnPropertyChanged(); OnPropertyChanged(nameof(TestReadiness)); } }
    public bool IsApplying { get => _isApplying; internal set { _isApplying = value; OnPropertyChanged(); OnPropertyChanged(nameof(ApplyButtonText)); } }
    public bool IsApplied { get => _isApplied; internal set { _isApplied = value; OnPropertyChanged(); OnPropertyChanged(nameof(TestReadiness)); OnPropertyChanged(nameof(ApplyButtonText)); } }
    public string ApplyButtonText => IsApplying ? "Mentés folyamatban…" : IsApplied ? "Módosítás mentve" : "Alkalmazás a forrásadatbázison";
    public string Status { get => _status; internal set { _status = value; OnPropertyChanged(); } }
    public RoutineTestReport? Report { get => _report; internal set { _report = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasReport)); OnPropertyChanged(nameof(CanApply)); OnPropertyChanged(nameof(ReportSummary)); OnPropertyChanged(nameof(TestResults)); } }
    public string ReportSummary => Report is null ? "" : Report.CanApply
        ? "A módosított SELECT-ek eredménye minden megadott esetben egyezik, és mindegyikhez van találatot adó teszt. A rutinmódosítás menthető."
        : Report.Cases.Count > 0 && Report.Cases.All(result => result.ResultsMatch)
            ? "Még nincs minden módosított SELECT-hez találatot adó teszteset. Kérj tesztérték-javaslatot, majd mérj újra. A rutinmódosítás még nem menthető."
            : "Nem minden módosított SELECT ellenőrzése sikerült. A rutinmódosítás nem menthető.";
    public IReadOnlyList<RoutineCaseResultViewModel> TestResults => Report?.Cases.Select(test => new RoutineCaseResultViewModel(test, () => _openPlans?.Invoke(this, test) ?? Task.CompletedTask)).ToArray() ?? [];
    public IReadOnlyList<RoutineTestCase> SnapshotCases() => Cases.Select(test => new RoutineTestCase(test.Name, test.Parameters.Select(parameter => parameter.SqlValue).ToArray())).ToArray();
    public void AddCase(bool notify = true)
    {
        if (Cases.Count >= 20) { Status = "Legfeljebb 20 teszteset adható meg. Új esethez törölj egy korábbit."; return; }
        var test = new RoutineTestCaseViewModel($"{Cases.Count + 1}. eset", Plan.Parameters, InputsChanged, remove =>
        {
            if (!CanEdit || Cases.Count <= 1) return;
            Cases.Remove(remove); NotifyCaseAvailability(); InputsChanged();
        });
        Cases.Add(test); NotifyCaseAvailability(); if (notify) InputsChanged();
    }
    internal int AddSuggestedCases(IReadOnlyList<RoutineSuggestedTestCase> suggestions)
    {
        int added = 0;
        var emptyPlaceholder = Cases.Count == 1 && Cases[0].Name == "1. eset" && Cases[0].Parameters.Count > 0 &&
            Cases[0].Parameters.All(parameter => string.IsNullOrWhiteSpace(parameter.SqlValue)) ? Cases[0] : null;
        foreach (var suggestion in suggestions.Take(3))
        {
            if (Cases.Count >= 20) break;
            if (suggestion.Arguments.Count != Plan.Parameters.Count ||
                !suggestion.NonEmptySqlNumbers.Any(number => Changes.Any(change => change.Number == number && change.CanTest)) ||
                Cases.Any(test => test.Parameters.Select(parameter => parameter.SqlValue).SequenceEqual(suggestion.Arguments))) continue;
            if (emptyPlaceholder is not null) { Cases.Remove(emptyPlaceholder); emptyPlaceholder = null; }
            AddCase(false);
            var test = Cases[^1];
            test.Name = string.IsNullOrWhiteSpace(suggestion.Name) ? $"Adatból javasolt {added + 1}. eset" : suggestion.Name;
            for (int i = 0; i < suggestion.Arguments.Count; i++) test.Parameters[i].SqlValue = suggestion.Arguments[i];
            test.SourceDescription = suggestion.SourceDescription + $" Találatot adott: SELECT {string.Join(", ", suggestion.NonEmptySqlNumbers)}. Az átírást még ellenőrizni és mérni kell.";
            added++;
        }
        if (added > 0) InputsChanged();
        return added;
    }
    private void NotifyCaseAvailability()
    {
        OnPropertyChanged(nameof(CanRemoveCases)); OnPropertyChanged(nameof(CanAddCase)); OnPropertyChanged(nameof(CanSuggestTestCases));
    }
    private void InputsChanged()
    {
        Revision++; InvalidateReport("A tesztesetek megváltoztak. Indíts új tesztet."); _changed();
    }
    internal void InvalidateReport(string status)
    {
        Report = null;
        if (!IsApplied && !_finished) { IsPreviewVisible = false; Status = Plan.HasChanges && !Plan.CanTest ? Plan.TestBlockReason : status; }
        OnPropertyChanged(nameof(CanTest)); OnPropertyChanged(nameof(CanApply)); OnPropertyChanged(nameof(TestReadiness));
    }
    internal void MarkFinished() { _finished = true; OnPropertyChanged(nameof(CanApply)); OnPropertyChanged(nameof(CanEdit)); }
    internal void RefreshAvailability(bool available, int pairs)
    {
        _available = available; _pairs = pairs;
        OnPropertyChanged(nameof(CanEdit)); OnPropertyChanged(nameof(CanTest)); OnPropertyChanged(nameof(CanPreview)); OnPropertyChanged(nameof(CanApply)); OnPropertyChanged(nameof(TestReadiness)); NotifyCaseAvailability();
    }
}

public sealed class RoutineCaseResultViewModel(RoutineCaseTestReport result, Func<Task>? openPlans = null)
{
    public bool HasPlans => result.Execution is not null;
    public ICommand OpenPlansCommand { get; } = new AsyncRelayCommand(() => openPlans?.Invoke() ?? Task.CompletedTask);
    public string Name => result.Name;
    public string Message => result.Message;
    public QueryBenchmark? Benchmark => result.Benchmark;
    public string TimeChange
    {
        get
        {
            if (result.ResultCheck.BothEmpty) return "Üres eredményből nem értékeljük a gyorsulást.";
            if (Benchmark is not { } benchmark) return "";
            double change = (benchmark.SuggestedMedian / benchmark.OriginalMedian - 1) * 100;
            if (benchmark.OriginalMedian <= 0 || benchmark.SuggestedMedian <= 0 || !double.IsFinite(change))
                return "A futásidők különbsége itt nem értékelhető.";
            bool overlap = benchmark.Samples.Min(sample => sample.OriginalMilliseconds) <= benchmark.Samples.Max(sample => sample.SuggestedMilliseconds)
                && benchmark.Samples.Min(sample => sample.SuggestedMilliseconds) <= benchmark.Samples.Max(sample => sample.OriginalMilliseconds);
            return Math.Abs(change) < 5 || overlap ? "A mérések alapján nincs egyértelmű különbség."
                : $"Ebben a tesztben {Math.Abs(change):N1}%-kal {(change < 0 ? "rövidebb" : "hosszabb")} futásidő.";
        }
    }
}

public sealed class RoutineTestCaseViewModel : ViewModelBase
{
    private string _name;
    private string _sourceDescription = "";
    private readonly Action _changed;
    public RoutineTestCaseViewModel(string name, IReadOnlyList<RoutineInputParameter> parameters, Action changed, Action<RoutineTestCaseViewModel> remove)
    {
        _name = name; _changed = changed;
        Parameters = parameters.Select(parameter => new RoutineParameterViewModel(parameter.Name, parameter.SqlType)).ToArray();
        foreach (var parameter in Parameters) parameter.PropertyChanged += (_, _) => { SourceDescription = ""; _changed(); };
        RemoveCommand = new AsyncRelayCommand(() => { remove(this); return Task.CompletedTask; });
    }
    public string Name { get => _name; set { if (_name == value) return; _name = value; OnPropertyChanged(); _changed(); } }
    public string SourceDescription { get => _sourceDescription; internal set { _sourceDescription = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasSourceDescription)); } }
    public bool HasSourceDescription => !string.IsNullOrWhiteSpace(SourceDescription);
    public IReadOnlyList<RoutineParameterViewModel> Parameters { get; }
    public ICommand RemoveCommand { get; }
}
