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
    private static readonly TimeSpan ApplyTimeout = TimeSpan.FromSeconds(60);
    private readonly IRoutineScanCatalogService _catalog;
    private readonly DatabaseSession _sourceSession;
    private readonly IRoutineOptimizationService _service;
    private CancellationTokenSource? _operation;
    private long _sourceVersion, _revision;
    private string _schema = "", _status = "Válassz rutint, vagy gyűjtsd össze a séma átírható rutinjait.";
    private bool _isApplying, _addingSuggestedCases;
    private RoutineOptimizationItemViewModel? _selected;

    public RoutineBatchViewModel(IRoutineScanCatalogService catalog, DatabaseSession sourceSession, IRoutineOptimizationService service)
    {
        _catalog = catalog;
        _sourceSession = sourceSession;
        _service = service;
        _sourceVersion = sourceSession.Version;
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        TestAllCommand = new AsyncRelayCommand(TestAllAsync);
        ApplyAllCommand = new AsyncRelayCommand(ApplyAllAsync);
        SuggestAllTestCasesCommand = new AsyncRelayCommand(SuggestAllTestCasesAsync);
        CancelCommand = new AsyncRelayCommand(() =>
        {
            Cancel();
            return Task.CompletedTask;
        });
    }

    public Func<RoutineSqlChange, RoutineCaseTestReport, Task>? PlansRequested { get; set; }
    public ICommand ScanCommand { get; }
    public ICommand TestAllCommand { get; }
    public ICommand ApplyAllCommand { get; }
    public ICommand SuggestAllTestCasesCommand { get; }
    public ICommand CancelCommand { get; }
    public bool IsBusy => _operation is not null;
    public bool IsApplying => _isApplying;
    public bool CanScan => !IsBusy && _sourceSession.HasConfiguration;
    public bool CanTestAll => CanScan && Items.Any(item => item.InputsReady && item.Plan.CanTest && item.Plan.HasChanges && !item.IsFinished);
    public bool CanSuggestAllTestCases => CanScan && Items.Any(item => item.CanSuggestTestCases);
    public bool CanApplyAll => CanScan && Items.Any(item => item.CanSaveVerified);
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
        _revision++;
        Cancel();
        Items = [];
        Skipped = [];
        SelectedItem = null;
        OnPropertyChanged(nameof(Items));
        OnPropertyChanged(nameof(Skipped));
        Status = "Válassz rutint, vagy gyűjtsd össze a séma átírható rutinjait.";
        RefreshAvailability();
    }
    public void Cancel()
    {
        if (_operation is null) return;
        _operation.Cancel();
        Status = "A folyamat megszakítása…";
    }
    private CancellationTokenSource BeginOperation(out Func<bool> isCurrent)
    {
        long revision = _revision, sourceVersion = _sourceSession.Version;
        isCurrent = () => revision == _revision && sourceVersion == _sourceSession.Version;
        return _operation = new CancellationTokenSource();
    }
    private void EndOperation(CancellationTokenSource cancellation)
    {
        if (_operation == cancellation) _operation = null;
        RefreshConnection();
    }
    private static string Describe(DatabaseConnectionOptions options) => $"{options.Database} · {options.Host}:{options.Port} · {options.Username}";
    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsApplying));
        OnPropertyChanged(nameof(CanScan));
        OnPropertyChanged(nameof(CanTestAll));
        OnPropertyChanged(nameof(HasReports));
        foreach (var item in Items)
            item.RefreshAvailability(!IsBusy && _sourceSession.HasConfiguration);
        OnPropertyChanged(nameof(CanSuggestAllTestCases));
        OnPropertyChanged(nameof(CanApplyAll));
    }
    private RoutineOptimizationItemViewModel CreateItem(RoutineOptimizationPlan plan)
        => new(plan, TestItemAsync, ApplyItemAsync, () =>
        {
            if (!_addingSuggestedCases) Cancel();
            RefreshAvailability();
        }, OpenPlansAsync, SuggestTestCasesAsync);

    private async Task OpenPlansAsync(RoutineOptimizationItemViewModel item, RoutineCaseTestReport result)
    {
        RefreshConnection();
        if (IsBusy || !Items.Contains(item) || item.Report is null || !item.Report.Cases.Contains(result) || result.Execution is null) return;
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

    public async Task LoadSelectedAsync(RoutineSource source, IReadOnlyList<string> values)
    {
        RefreshConnection();
        if (IsBusy || !_sourceSession.HasConfiguration) return;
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
            for (int i = 0; i < Math.Min(values.Count, item.Cases[0].Parameters.Count); i++)
                item.Cases[0].Parameters[i].SqlValue = values[i];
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

    public async Task ScanAsync()
    {
        RefreshConnection();
        if (!CanScan) return;
        Reset();
        var (options, password) = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        Status = "A rutinok betöltése és az SQL-módosítások előkészítése…";
        RefreshAvailability();
        try
        {
            var sources = await _catalog.ListAllAsync(options, password, SchemaFilter.Trim(), cancellation.Token);
            var prepared = await RoutineOptimizationDiscovery.PrepareAsync(sources, _service, options, password, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (!isCurrent()) return;
            Items = prepared.Plans.Select(CreateItem).ToArray();
            Skipped = prepared.Skipped;
            SelectedItem = Items.FirstOrDefault();
            OnPropertyChanged(nameof(Items));
            OnPropertyChanged(nameof(Skipped));
            Status = $"{sources.Count} rutinból {Items.Count} vizsgálatra előkészíthető; {Skipped.Count} kihagyás. A tesztelés külön indítható.";
        }
        catch (OperationCanceledException)
        {
            if (isCurrent()) Status = "A rutinok összegyűjtése megszakadt.";
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineWorkspace.Scan", ex);
            if (isCurrent()) Status = "A rutinok betöltése nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat.";
        }
        finally
        {
            EndOperation(cancellation);
        }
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
        var source = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        RefreshAvailability();
        int completed = 0, addedTotal = 0, needsAttention = 0, failed = 0;
        try
        {
            foreach (var item in items)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (!isCurrent()) return;
                long itemRevision = item.Revision;
                var arguments = item.Cases.FirstOrDefault()?.Parameters.Select(parameter => parameter.SqlValue).ToArray() ?? [];
                item.IsSuggestingTestCases = true;
                string prefix = selected is null ? $"{completed + 1}/{items.Length} · {item.Title}: " : "";
                Status = prefix + (item.Status = "Tesztértékek gyűjtése az adatbázisból…");
                bool ItemIsCurrent() => isCurrent() && Items.Contains(item) && item.Revision == itemRevision;
                try
                {
                    RoutineTestValueSuggestions suggestions;
                    using (var progress = new OperationProgress<string>(message =>
                    {
                        if (ReferenceEquals(_operation, cancellation) && item.IsSuggestingTestCases && ItemIsCurrent() && !cancellation.IsCancellationRequested)
                            Status = prefix + (item.Status = message);
                    }))
                        suggestions = await _service.SuggestTestCasesAsync(item.Plan, arguments, source.Options, source.Password, progress, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!ItemIsCurrent()) return;
                    int added;
                    // A saját javaslataink beillesztése nem felhasználói szerkesztés: nem szakíthatja meg a következő rutin keresését.
                    _addingSuggestedCases = true;
                    try
                    {
                        added = item.AddSuggestedCases(suggestions.Cases);
                    }
                    finally
                    {
                        _addingSuggestedCases = false;
                    }
                    addedTotal += added;
                    string outcome = suggestions.Message;
                    if (suggestions.Cases.Count > 0 && added == 0)
                        outcome = (outcome + " A javasolt értékek már szerepelnek a tesztesetek között.").Trim();
                    if (suggestions.Cases.Count > 0 && !item.InputsReady)
                        outcome = (outcome + " A korábbi hiányos eseteket töltsd ki vagy töröld a mérés előtt.").Trim();
                    if (suggestions.Cases.Count == 0 && string.IsNullOrWhiteSpace(outcome))
                        outcome = "Nem készült tesztérték-javaslat. Adj meg értékeket kézzel.";
                    item.Status = outcome;
                    if (!string.IsNullOrWhiteSpace(outcome)) needsAttention++;
                    Status = string.IsNullOrWhiteSpace(outcome) ? "" : prefix + outcome;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    if (ItemIsCurrent()) item.Status = "A tesztértékek keresése megszakadt. A megadott értékek megmaradtak.";
                    throw;
                }
                catch (Exception ex)
                {
                    DiagnosticLog.Default.Write("RoutineWorkspace.TestValues", ex);
                    if (!ItemIsCurrent()) return;
                    item.Status = ex is ArgumentException or FormatException or InvalidOperationException ? ex.Message
                        : "A tesztértékek keresése nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat.";
                    Status = prefix + item.Status;
                    failed++;
                }
                finally
                {
                    item.IsSuggestingTestCases = false;
                }
                completed++;
            }
            if (selected is null && isCurrent())
                Status = failed == 0 && needsAttention == 0 ? ""
                    : $"{failed} keresés nem sikerült; {needsAttention} rutin tesztértékeinél további jelzés van. Az indoklás az érintett rutinnál látható.";
        }
        catch (OperationCanceledException)
        {
            if (isCurrent()) Status = selected is null
                ? $"A tesztértékek keresése megszakadt. {completed} rutin feldolgozása és {addedTotal} új teszteset megmaradt."
                : "A tesztértékek keresése megszakadt. A megadott értékek megmaradtak.";
        }
        finally
        {
            EndOperation(cancellation);
        }
    }

    public Task TestAllAsync() => TestItemsAsync(null);
    public Task TestItemAsync(RoutineOptimizationItemViewModel item) => TestItemsAsync(item);
    private async Task TestItemsAsync(RoutineOptimizationItemViewModel? selected)
    {
        RefreshConnection();
        if (!CanTestAll) return;
        var items = selected is null ? Items.Where(item => item.CanTest).ToArray() : Items.Contains(selected) && selected.CanTest ? [selected] : [];
        if (items.Length == 0) return;
        int incomplete = selected is null ? Items.Count(item => !item.IsFinished && item.Plan.CanTest && item.Plan.HasChanges && !item.InputsReady) : 0;
        var source = _sourceSession.GetConnectionDetails();
        using var cancellation = BeginOperation(out var isCurrent);
        RefreshAvailability();
        int completed = 0, saveable = 0, failed = 0;
        try
        {
            foreach (var item in items)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (!isCurrent()) return;
                long itemRevision = item.Revision;
                var cases = item.SnapshotCases();
                int pairs = RewriteMeasurementPolicy.DefaultPairs;
                item.InvalidateReport("A SELECT-ek ellenőrzése és mérése folyamatban…");
                item.IsTesting = true;
                Status = "SELECT-ek ellenőrzése: " + item.Title;
                try
                {
                    RoutineTestReport report;
                    using (var progress = new OperationProgress<string>(message =>
                    {
                        if (ReferenceEquals(_operation, cancellation) && item.IsTesting && isCurrent()
                            && item.Revision == itemRevision && !cancellation.IsCancellationRequested)
                            item.Status = message;
                    }))
                        report = await _service.TestAsync(item.Plan, cases, pairs, source.Options, source.Password, progress, cancellation.Token);
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (!isCurrent() || item.Revision != itemRevision) return;
                    var expected = new RoutineTestRequest(item.Plan.Source.Routine, item.Plan.Source.Definition, item.Plan.ReplacementDefinition, cases, pairs).Fingerprint;
                    if (report.RequestFingerprint != expected) throw new InvalidOperationException("A teszteredmény nem ehhez a rutinverzióhoz és tesztesethez tartozik.");
                    item.Report = report;
                    item.Status = report.Message;
                    completed++;
                    if (report.CanApply) saveable++;
                    else failed++;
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
                    failed++;
                }
                finally
                {
                    item.IsTesting = false;
                }
            }
            if (isCurrent())
            {
                Status = $"{completed} rutin SELECT-jeinek vizsgálata befejeződött; {saveable} rutin menthető; {failed} rutinnál az ellenőrzés vagy mérés nem adott menthető eredményt.";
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

    public Task ApplyAllAsync() => ApplyItemsAsync(null);
    private Task ApplyItemAsync(RoutineOptimizationItemViewModel item) => ApplyItemsAsync(item);

    private async Task ApplyItemsAsync(RoutineOptimizationItemViewModel? selected)
    {
        RefreshConnection();
        if (IsBusy || !_sourceSession.HasConfiguration) return;
        var items = (selected is null ? Items.Where(item => item.CanSaveVerified)
            : Items.Contains(selected) && selected.CanApply ? [selected] : Enumerable.Empty<RoutineOptimizationItemViewModel>())
            .Select(item => (Item: item, Report: item.Report!, Revision: item.Revision)).ToArray();
        if (items.Length == 0) return;
        int skipped = selected is null ? Items.Count - items.Length : 0;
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
                using var itemCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
                itemCancellation.CancelAfter(ApplyTimeout);
                item.IsApplying = true;
                item.Status = "A rutin módosításának mentése folyamatban…";
                Status = selected is null ? $"{handled + 1}/{items.Length} · {item.Title}: {item.Status}" : item.Status;
                try
                {
                    await _service.ApplyAsync(item.Plan, entry.Report, source.Options, source.Password, itemCancellation.Token);
                    // A sikeres COMMIT visszaigazolását egy később érkező megszakítás sem változtatja meg.
                    item.IsApplied = true;
                    item.Status = "Mentve";
                    saved++;
                }
                catch (RoutineCommitUncertainException ex)
                {
                    item.MarkFinished();
                    item.Status = ex.Message;
                    uncertain++;
                }
                catch (OperationCanceledException)
                {
                    item.InvalidateReport(cancellation.IsCancellationRequested
                        ? "A mentés megszakadt. A módosítás nem lett véglegesítve. Újabb mentés előtt indíts új tesztet."
                        : "A mentés túllépte az időkorlátot. Újabb mentés előtt indíts új tesztet.");
                    if (cancellation.IsCancellationRequested)
                    {
                        interrupted++;
                        throw;
                    }
                    failed++;
                }
                catch (Exception ex)
                {
                    DiagnosticLog.Default.Write("RoutineWorkspace.Apply", ex);
                    item.InvalidateReport(ex is InvalidOperationException ? ex.Message : "A mentés nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat.");
                    failed++;
                }
                finally
                {
                    item.IsApplying = false;
                    handled++;
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            _isApplying = false;
            if (_operation == cancellation) _operation = null;
            if (isCurrent())
            {
                if (selected is not null) Status = selected.IsApplied ? "" : selected.Status;
                else
                {
                    Status = $"{saved} rutin mentve; {failed} mentés nem sikerült; {uncertain} mentés kimenetele bizonytalan; {skipped} rutin kimaradt.";
                    if (cancellation.IsCancellationRequested)
                        Status = $"A mentés megszakadt. {Status} {interrupted} mentés megszakadt; {items.Length - handled} mentés nem indult el.";
                }
            }
            RefreshConnection();
        }
    }
}

public sealed class RoutineOptimizationItemViewModel : ViewModelBase
{
    private readonly Action _changed;
    private readonly Func<RoutineOptimizationItemViewModel, RoutineCaseTestReport, Task>? _openPlans;
    private bool _available, _isPreviewVisible, _isTesting, _isApplying, _isApplied, _finished, _isSuggestingTestCases;
    private RoutineTestReport? _report;
    private string _status;
    public RoutineOptimizationItemViewModel(RoutineOptimizationPlan plan, Func<RoutineOptimizationItemViewModel, Task> test,
        Func<RoutineOptimizationItemViewModel, Task> apply, Action changed,
        Func<RoutineOptimizationItemViewModel, RoutineCaseTestReport, Task>? openPlans = null,
        Func<RoutineOptimizationItemViewModel, Task>? suggestTestCases = null)
    {
        Plan = plan;
        _changed = changed;
        _openPlans = openPlans;
        _status = plan.HasChanges ? plan.CanTest ? "Add meg a tesztértékeket, majd indítsd a SELECT-ek ellenőrzését és mérését." : plan.TestBlockReason : "Nincs alkalmazható átírás.";
        TestCommand = new AsyncRelayCommand(() => test(this));
        ApplyCommand = new AsyncRelayCommand(() => apply(this));
        PreviewCommand = new AsyncRelayCommand(() =>
        {
            if (CanPreview) IsPreviewVisible = !IsPreviewVisible;
            return Task.CompletedTask;
        });
        AddCaseCommand = new AsyncRelayCommand(() =>
        {
            if (CanAddCase) AddCase();
            return Task.CompletedTask;
        });
        SuggestTestCasesCommand = new AsyncRelayCommand(() => CanSuggestTestCases ? suggestTestCases?.Invoke(this) ?? Task.CompletedTask : Task.CompletedTask);
        AddCase(false);
    }
    public RoutineOptimizationPlan Plan { get; }
    public string Title => Plan.Source.Routine.Signature;
    public string ListTitle => $"{Plan.Source.Routine.Schema}.{Plan.Source.Routine.Name}";
    public string TestabilityLabel => Plan.HasChanges && Plan.CanTest ? "Tesztelhető" : "Nem tesztelhető";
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
    public bool CanAddCase => CanEdit && Cases.Count < RoutineTestRequest.MaximumCases;
    public bool CanSuggestTestCases => CanAddCase && Plan.CanTest && Plan.Parameters.Count > 0;
    public bool CanSuggestNonEmptyCase => Report?.NeedsNonEmptyCase == true && Plan.Parameters.Count > 0;
    public bool CanTest => CanEdit && Plan.CanTest && Plan.HasChanges && InputsReady;
    public bool CanPreview => _available && Plan.HasChanges;
    public string TestReadiness => IsApplied ? ""
        : _finished ? "A mentés kimenetelét ellenőrizd az adatbázisban, majd töltsd be újra a rutint."
        : !Plan.HasChanges ? "Nincs alkalmazható SQL-módosítás."
        : !Plan.CanTest ? Plan.TestBlockReason
        : IsSuggestingTestCases ? "Kis adatmintából gyűjtünk tesztértékeket."
        : !InputsReady ? "Hiányzó tesztérték: " + string.Join(", ", Cases.SelectMany(test => test.Parameters.Where(parameter => string.IsNullOrWhiteSpace(parameter.SqlValue)).Select(parameter => test.Name + " · " + parameter.Label)))
        : IsTesting ? "A SELECT-ek ellenőrzése és mérése folyamatban van."
        : "";
    public bool CanSaveVerified => _available && !_finished && !IsApplied && Report?.CanApply == true &&
        Report.RequestFingerprint == new RoutineTestRequest(Plan.Source.Routine, OriginalDefinition, SuggestedDefinition, SnapshotCases(), RewriteMeasurementPolicy.DefaultPairs).Fingerprint;
    public bool CanApply => CanSaveVerified && IsPreviewVisible;
    public bool HasReport => Report is not null;
    public bool IsPreviewVisible
    {
        get => _isPreviewVisible;
        private set
        {
            _isPreviewVisible = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanApply));
        }
    }
    public bool IsSuggestingTestCases
    {
        get => _isSuggestingTestCases;
        internal set
        {
            _isSuggestingTestCases = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TestReadiness));
        }
    }
    public bool IsTesting
    {
        get => _isTesting;
        internal set
        {
            _isTesting = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TestReadiness));
        }
    }
    public bool IsApplying
    {
        get => _isApplying;
        internal set
        {
            _isApplying = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ApplyButtonText));
        }
    }
    public bool IsApplied
    {
        get => _isApplied;
        internal set
        {
            _isApplied = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TestReadiness));
            OnPropertyChanged(nameof(ApplyButtonText));
            OnPropertyChanged(nameof(CanSaveVerified));
            OnPropertyChanged(nameof(CanApply));
            OnPropertyChanged(nameof(HasStatus));
        }
    }
    public string ApplyButtonText => IsApplying ? "Mentés folyamatban…" : IsApplied ? "Módosítás mentve" : "Alkalmazás a forrásadatbázison";
    public bool HasStatus => !IsApplied && !string.IsNullOrWhiteSpace(Status);
    public string Status
    {
        get => _status;
        internal set
        {
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasStatus));
        }
    }
    public RoutineTestReport? Report
    {
        get => _report;
        internal set
        {
            _report = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasReport));
            OnPropertyChanged(nameof(CanApply));
            OnPropertyChanged(nameof(CanSaveVerified));
            OnPropertyChanged(nameof(CanSuggestNonEmptyCase));
            OnPropertyChanged(nameof(ReportSummary));
            OnPropertyChanged(nameof(TestResults));
        }
    }
    public string ReportSummary => Report is null ? "" : Report.CanApply
        ? "A módosított SELECT-ek eredménye minden megadott esetben egyezik, és mindegyikhez van találatot adó teszt. A rutinmódosítás menthető."
        : Report.Cases.Count > 0 && Report.Cases.All(result => result.ResultsMatch)
            ? !Report.Completed
                ? "Az eredmények egyeznek, de az ismételt futásidőmérés nem fejeződött be. A rutinmódosítás nem menthető."
                : Plan.Parameters.Count == 0
                    ? "A módosított SELECT-ek között van olyan, amelynél mindkét változat 0 sort adott. Az érintett táblákban nincs adat, vagy a szűrés és a kapcsolás nem hagyott találatot. Ennek a rutinnak nincs bemeneti paramétere; a mentéshez olyan adatokkal is kell mérés, amelyekre a SELECT visszaad sort."
                    : "Még nincs minden módosított SELECT-hez találatot adó teszteset. Kérj tesztérték-javaslatot, majd mérj újra. A rutinmódosítás még nem menthető."
            : "Nem minden módosított SELECT ellenőrzése sikerült. A rutinmódosítás nem menthető.";
    public IReadOnlyList<RoutineCaseResultViewModel> TestResults => Report?.Cases.Select(test => new RoutineCaseResultViewModel(test, () => _openPlans?.Invoke(this, test) ?? Task.CompletedTask)).ToArray() ?? [];
    public IReadOnlyList<RoutineTestCase> SnapshotCases() => Cases.Select(test => new RoutineTestCase(test.Name, test.Parameters.Select(parameter => parameter.SqlValue).ToArray())).ToArray();
    public void AddCase(bool notify = true)
    {
        if (Cases.Count >= RoutineTestRequest.MaximumCases)
        {
            Status = $"Legfeljebb {RoutineTestRequest.MaximumCases} teszteset adható meg. Új esethez törölj egy korábbit.";
            return;
        }
        var test = new RoutineTestCaseViewModel($"{Cases.Count + 1}. eset", Plan.Parameters, InputsChanged, remove =>
        {
            if (!CanEdit || Cases.Count <= 1) return;
            Cases.Remove(remove);
            NotifyCaseAvailability();
            InputsChanged();
        });
        Cases.Add(test);
        NotifyCaseAvailability();
        if (notify) InputsChanged();
    }
    internal int AddSuggestedCases(IReadOnlyList<RoutineSuggestedTestCase> suggestions)
    {
        int added = 0;
        var emptyPlaceholder = Cases.Count == 1 && Cases[0].Name == "1. eset" && Cases[0].Parameters.Count > 0 &&
            Cases[0].Parameters.All(parameter => string.IsNullOrWhiteSpace(parameter.SqlValue)) ? Cases[0] : null;
        foreach (var suggestion in suggestions)
        {
            if (Cases.Count >= RoutineTestRequest.MaximumCases) break;
            if (suggestion.Arguments.Count != Plan.Parameters.Count ||
                Cases.Any(test => test.Parameters.Select(parameter => parameter.SqlValue).SequenceEqual(suggestion.Arguments))) continue;
            if (emptyPlaceholder is not null)
            {
                Cases.Remove(emptyPlaceholder);
                emptyPlaceholder = null;
            }
            AddCase(false);
            var test = Cases[^1];
            test.Name = string.IsNullOrWhiteSpace(suggestion.Name) ? $"Javasolt {added + 1}. eset" : suggestion.Name;
            for (int i = 0; i < suggestion.Arguments.Count; i++)
                test.Parameters[i].SqlValue = suggestion.Arguments[i];
            added++;
            break;
        }
        if (added > 0) InputsChanged();
        return added;
    }
    private void NotifyCaseAvailability()
    {
        OnPropertyChanged(nameof(CanRemoveCases));
        OnPropertyChanged(nameof(CanAddCase));
        OnPropertyChanged(nameof(CanSuggestTestCases));
    }
    private void InputsChanged()
    {
        Revision++;
        InvalidateReport("A tesztesetek megváltoztak. Indíts új tesztet.");
        _changed();
    }
    internal void InvalidateReport(string status)
    {
        Report = null;
        if (!IsApplied && !_finished)
        {
            IsPreviewVisible = false;
            Status = Plan.HasChanges && !Plan.CanTest ? Plan.TestBlockReason : status;
        }
        OnPropertyChanged(nameof(CanTest));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanSaveVerified));
        OnPropertyChanged(nameof(TestReadiness));
    }
    internal void MarkFinished()
    {
        _finished = true;
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanSaveVerified));
        OnPropertyChanged(nameof(CanEdit));
    }
    internal void RefreshAvailability(bool available)
    {
        _available = available;
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanTest));
        OnPropertyChanged(nameof(CanPreview));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(CanSaveVerified));
        OnPropertyChanged(nameof(TestReadiness));
        NotifyCaseAvailability();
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
            if (result.ResultCheck.BothEmpty) return "";
            if (Benchmark is not { } benchmark) return "";
            if (!benchmark.TryGetChangePercent(out double change))
                return "A futásidők különbsége itt nem értékelhető.";
            return benchmark.IsSmallDifference(change) ? "A mérések alapján nincs egyértelmű különbség."
                : $"Ebben a tesztben {Math.Abs(change):N1}%-kal {(change < 0 ? "rövidebb" : "hosszabb")} futásidő.";
        }
    }
}

public sealed class RoutineTestCaseViewModel : ViewModelBase
{
    private string _name;
    private readonly Action _changed;
    public RoutineTestCaseViewModel(string name, IReadOnlyList<RoutineInputParameter> parameters, Action changed, Action<RoutineTestCaseViewModel> remove)
    {
        _name = name;
        _changed = changed;
        Parameters = parameters.Select(parameter => new RoutineParameterViewModel(parameter.Name, parameter.SqlType)).ToArray();
        foreach (var parameter in Parameters)
            parameter.PropertyChanged += (_, _) => _changed();
        RemoveCommand = new AsyncRelayCommand(() =>
        {
            remove(this);
            return Task.CompletedTask;
        });
    }
    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            OnPropertyChanged();
            _changed();
        }
    }
    public IReadOnlyList<RoutineParameterViewModel> Parameters { get; }
    public ICommand RemoveCommand { get; }
}
