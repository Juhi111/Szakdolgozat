using System.Windows.Input;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public sealed class RoutineBatchViewModel : ViewModelBase
{
    private readonly IRoutineScanCatalogService _catalog;
    private readonly DatabaseSession _session;
    private readonly IQuickOptimizationMeasurementService? _measurement;
    private readonly RoutineBatchAnalysisService _analysis;
    private CancellationTokenSource? _operation;
    private long _connectionVersion, _revision;
    private string _schema = "", _status = "A keresés az összes felhasználói rutint bejárja, és csak az átírható SELECT-eket listázza. Mérés külön kérésre indul.";
    private RoutineBatchItemViewModel? _selected;
    public RoutineBatchViewModel(IRoutineScanCatalogService catalog, DatabaseSession session, IAnalysisWorkflowService workflow,
        SqlRewriteService rewrite, IQuickOptimizationMeasurementService? measurement = null)
    {
        _catalog = catalog; _session = session; _measurement = measurement; _analysis = new(rewrite); _connectionVersion = session.Version;
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        MeasureAllCommand = new AsyncRelayCommand(MeasureAllAsync);
        CancelCommand = new AsyncRelayCommand(() => { Cancel(); return Task.CompletedTask; });
    }
    public Func<SqlRewriteComparison, string, Task>? RecordMeasurement { get; set; }
    public Action<SqlRewriteComparison>? ShowComparison { get; set; }
    public Action<SqlRewriteComparison>? OpenComparison { get; set; }
    public Action? InvalidateComparison { get; set; }
    public ICommand ScanCommand { get; }
    public ICommand MeasureAllCommand { get; }
    public ICommand CancelCommand { get; }
    public bool IsBusy => _operation is not null;
    public bool CanScan => !IsBusy && _session.HasConfiguration;
    public bool CanMeasureAll => CanScan && _measurement is not null && Items.Any(i => i.IsReady && i.Cards.Count > 0);
    public bool HasMeasurements => Items.Any(i => i.HasMeasurement);
    public bool CanOpenMeasurements => !IsBusy && HasMeasurements;
    public string NextStep => "Válassz balról egy megmért SELECT-et. Jobbra látod az új SQL-t és a mérési eredményeket; a Mért tervek megnyitása gomb a Tervek fülre visz. A rutin mentéséhez az SQL és rutin nézetben válaszd ki és ellenőrizd a rutint.";
    public bool QuickMeasurement { get; set; }
    public string SchemaFilter
    {
        get => _schema;
        set { if (_schema == value) return; _schema = value; Invalidate(); Status = "A séma megváltozott. Indíts új keresést."; OnPropertyChanged(); }
    }
    public string Status { get => _status; private set { _status = value; OnPropertyChanged(); } }
    public IReadOnlyList<RoutineBatchItemViewModel> Items { get; private set; } = [];
    public IReadOnlyList<RoutineBatchSkip> Skipped { get; private set; } = [];
    public RoutineBatchItemViewModel? SelectedItem { get => _selected; set { _selected = value; OnPropertyChanged(); } }

    public void RefreshConnection()
    {
        if (_connectionVersion != _session.Version)
        {
            _connectionVersion = _session.Version; Invalidate(); Status = "A kapcsolat megváltozott. Indíts új keresést.";
        }
        RefreshAvailability();
    }
    public void Cancel()
    {
        if (_operation is null) return;
        _operation.Cancel(); Status = "A művelet megszakítása…";
    }
    private void Invalidate()
    {
        _revision++; Cancel(); Items = []; Skipped = []; SelectedItem = null; InvalidateComparison?.Invoke();
        OnPropertyChanged(nameof(Items)); OnPropertyChanged(nameof(Skipped)); RefreshAvailability();
    }
    public void Reset()
    {
        Invalidate();
        Status = "A keresés az összes felhasználói rutint bejárja, és csak az átírható SELECT-eket listázza. Mérés külön kérésre indul.";
    }
    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(IsBusy)); OnPropertyChanged(nameof(CanScan)); OnPropertyChanged(nameof(CanMeasureAll));
        OnPropertyChanged(nameof(HasMeasurements)); OnPropertyChanged(nameof(CanOpenMeasurements));
        foreach (var item in Items)
        {
            item.CanOpenMeasurement = !IsBusy && item.HasMeasurement;
            foreach (var card in item.Cards) card.CanMeasure = !IsBusy && item.IsReady && _session.HasConfiguration && _measurement is not null;
        }
    }

    public bool OpenMeasuredComparison(SqlRewriteComparison? comparison)
    {
        RefreshConnection();
        if (IsBusy || comparison?.Execution is null || !Items.Any(item => item.Cards.Any(card => ReferenceEquals(card.Comparison, comparison)))) return false;
        OpenComparison?.Invoke(comparison);
        return OpenComparison is not null;
    }

    public async Task ScanAsync()
    {
        RefreshConnection(); if (!CanScan) return;
        Invalidate();
        long revision = _revision, connection = _session.Version;
        var (options, password) = _session.GetConnectionDetails();
        using var cancellation = new CancellationTokenSource(); _operation = cancellation;
        var token = cancellation.Token; Status = "A rutindefiníciók lekérése és a SELECT-ek vizsgálata…"; RefreshAvailability();
        bool IsCurrent() => revision == _revision && connection == _session.Version;
        try
        {
            var sources = await _catalog.ListAllAsync(options, password, SchemaFilter.Trim(), token);
            var result = await Task.Run(() => _analysis.Scan(sources, token), token);
            token.ThrowIfCancellationRequested(); if (!IsCurrent()) return;
            Items = result.Candidates.Select(candidate => new RoutineBatchItemViewModel(candidate, _analysis, MeasureAsync, Cancel, () =>
            {
                Cancel(); InvalidateComparison?.Invoke(); RefreshAvailability();
            }, comparison => OpenMeasuredComparison(comparison))).ToArray();
            Skipped = result.Skipped; SelectedItem = Items.FirstOrDefault();
            OnPropertyChanged(nameof(Items)); OnPropertyChanged(nameof(Skipped));
            Status = $"{result.RoutineCount} rutin, {result.SelectCount} vizsgált SELECT, {Items.Count} átírható SELECT; {Skipped.Count} kihagyás. Mérés nem történt. Paraméterfüggő átírásokhoz konkrét tesztértékek is szükségesek lehetnek.";
        }
        catch (OperationCanceledException) { if (IsCurrent()) Status = "A keresés megszakítva."; }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineBatch.Scan", ex);
            if (IsCurrent()) Status = "A rutinok vizsgálata nem sikerült. Ellenőrizd a kapcsolatot és a jogosultságokat; a részletek a naplóban találhatók.";
        }
        finally { if (_operation == cancellation) _operation = null; RefreshConnection(); }
    }

    public Task MeasureAllAsync() => MeasureItemsAsync(null, null);
    private Task MeasureAsync(RoutineBatchItemViewModel item, QuickOptimizationSuggestionViewModel card) => MeasureItemsAsync(item, card);
    private async Task MeasureItemsAsync(RoutineBatchItemViewModel? selected, QuickOptimizationSuggestionViewModel? selectedCard)
    {
        RefreshConnection(); if (!CanMeasureAll || _measurement is null) return;
        var rows = selected is null ? Items.Where(i => i.IsReady).ToArray()
            : Items.Contains(selected) && selected.IsReady && selected.Cards.Contains(selectedCard!) ? [selected] : [];
        if (rows.Length == 0) return;
        long revision = _revision, connection = _session.Version;
        var (options, password) = _session.GetConnectionDetails();
        int measurementPairs = QuickMeasurement ? 3 : 5;
        using var cancellation = new CancellationTokenSource(); _operation = cancellation;
        var token = cancellation.Token; RefreshAvailability();
        int completed = 0, failed = 0, unready = selected is null ? Items.Count(i => !i.IsReady) : 0;
        bool IsCurrent() => revision == _revision && connection == _session.Version;
        try
        {
            foreach (var item in rows)
            {
                token.ThrowIfCancellationRequested(); if (!IsCurrent()) return;
                long itemRevision = item.Revision;
                string? currentDefinition = await _catalog.GetDefinitionAsync(options, password, item.Candidate.Source.Routine, token);
                token.ThrowIfCancellationRequested(); if (!IsCurrent() || itemRevision != item.Revision) return;
                if (!string.Equals(currentDefinition, item.Candidate.Source.Definition, StringComparison.Ordinal))
                {
                    item.MarkStale(); InvalidateComparison?.Invoke(); failed++; continue;
                }
                var cards = selectedCard is null ? item.Cards.ToArray() : [selectedCard];
                foreach (var card in cards)
                {
                    token.ThrowIfCancellationRequested(); if (!IsCurrent() || itemRevision != item.Revision) return;
                    card.Comparison = null; item.NotifyMeasurement(); card.IsMeasuring = card.CanCancel = true;
                    Status = $"Ellenőrzés és mérés: {item.Title}";
                    var progress = new Progress<string>(message =>
                    {
                        if (IsCurrent() && itemRevision == item.Revision && !token.IsCancellationRequested) card.MeasurementStatus = message;
                    });
                    try
                    {
                        var result = await _measurement.MeasureAsync(card.Suggestion, options, password, measurementPairs, progress, token);
                        token.ThrowIfCancellationRequested(); if (!IsCurrent() || itemRevision != item.Revision) return;
                        card.Comparison = result; completed++; card.MeasurementStatus = "Az ellenőrzés és mérés elkészült.";
                        item.NotifyMeasurement(); ShowComparison?.Invoke(result);
                        if (RecordMeasurement is not null)
                        {
                            try { await RecordMeasurement(result, item.Title); }
                            catch (Exception ex)
                            {
                                DiagnosticLog.Default.Write("RoutineBatch.History", ex);
                                card.MeasurementStatus = "A mérés elkészült, az előzmény mentése nem sikerült.";
                            }
                        }
                    }
                    catch (OperationCanceledException) { card.MeasurementStatus = "A mérés megszakítva."; throw; }
                    catch (Exception ex)
                    {
                        DiagnosticLog.Default.Write("RoutineBatch.Measurement", ex); failed++;
                        card.MeasurementStatus = ex is RewriteMetadataException metadata ? metadata.Check.Description
                            : ex is DatabaseOperationException ? ex.Message : "A mérés nem sikerült. Ellenőrizd a tesztértékeket, a kapcsolatot és a naplót.";
                    }
                    finally { card.IsMeasuring = card.CanCancel = false; }
                }
            }
            if (IsCurrent())
            {
                if (SelectedItem?.HasMeasurement != true) SelectedItem = Items.FirstOrDefault(item => item.HasMeasurement) ?? SelectedItem;
                Status = $"{completed} ellenőrzés és mérés elkészült, {failed} nem sikerült vagy elavult; {unready} SELECT-hez még tesztérték vagy új keresés szükséges. A rutinokat nem módosítottuk.";
            }
        }
        catch (OperationCanceledException) { if (IsCurrent()) Status = $"A mérés megszakítva. {completed} mérés készült el."; }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("RoutineBatch.MeasurementSource", ex);
            if (IsCurrent()) Status = "A rutin aktuális definícióját nem sikerült ellenőrizni, a további mérések leálltak.";
        }
        finally { if (_operation == cancellation) _operation = null; RefreshConnection(); }
    }
}

public sealed class RoutineBatchItemViewModel : ViewModelBase
{
    private readonly RoutineBatchAnalysisService _analysis;
    private readonly Func<RoutineBatchItemViewModel, QuickOptimizationSuggestionViewModel, Task> _measure;
    private readonly Action _cancel, _changed;
    private bool _stale, _canOpenMeasurement;
    public RoutineBatchItemViewModel(RoutineBatchCandidate candidate, RoutineBatchAnalysisService analysis,
        Func<RoutineBatchItemViewModel, QuickOptimizationSuggestionViewModel, Task> measure, Action cancel, Action changed, Action<SqlRewriteComparison> show)
    {
        Candidate = candidate; _analysis = analysis; _measure = measure; _cancel = cancel; _changed = changed;
        Parameters = candidate.Preparation.Parameters.Select(p => new RoutineParameterViewModel(p.Name, p.Type)).ToArray();
        foreach (var parameter in Parameters) parameter.PropertyChanged += (_, _) => { Revision++; Rebuild(); _changed(); };
        ShowResultCommand = new AsyncRelayCommand(() => { if (CanOpenMeasurement && Cards.Select(c => c.Comparison).FirstOrDefault(c => c?.Execution is not null) is { } result) show(result); return Task.CompletedTask; });
        Rebuild();
    }
    public RoutineBatchCandidate Candidate { get; }
    public long Revision { get; private set; }
    public string Title => $"{Candidate.Source.Routine.Signature} · SELECT {Candidate.SelectNumber}";
    public IReadOnlyList<RoutineParameterViewModel> Parameters { get; }
    public IReadOnlyList<QuickOptimizationSuggestionViewModel> Cards { get; private set; } = [];
    public bool IsReady { get; private set; }
    public string PreparationStatus { get; private set; } = "";
    public ICommand ShowResultCommand { get; }
    public bool HasMeasurement => Cards.Any(c => c.HasMeasurement);
    public bool CanOpenMeasurement { get => _canOpenMeasurement; internal set { _canOpenMeasurement = value; OnPropertyChanged(); } }
    public string DisplayStatus => HasMeasurement ? $"{Cards.Count(c => c.HasMeasurement)} változat megmérve. Az eredmény és a tervek megnyithatók." : PreparationStatus;
    public void NotifyMeasurement() { OnPropertyChanged(nameof(HasMeasurement)); OnPropertyChanged(nameof(DisplayStatus)); }
    internal void MarkStale()
    {
        _stale = true; Revision++; IsReady = false;
        foreach (var card in Cards) { card.Comparison = null; card.CanMeasure = false; }
        PreparationStatus = "A rutin definíciója megváltozott vagy megszűnt. Indíts új keresést.";
        OnPropertyChanged(nameof(IsReady)); OnPropertyChanged(nameof(PreparationStatus)); NotifyMeasurement();
    }
    private void Rebuild()
    {
        if (_stale) return;
        IsReady = false;
        IReadOnlyList<SqlRewriteSuggestion> suggestions = Candidate.Suggestions;
        try
        {
            string sql = Candidate.Preparation.BuildSql(Parameters.Select(p => p.SqlValue).ToArray());
            suggestions = _analysis.Suggest(sql); IsReady = suggestions.Count > 0;
            PreparationStatus = IsReady ? "A tesztértékekkel előkészített SELECT külön kérésre mérhető." : "Ezekkel a tesztértékekkel nincs átírási javaslat.";
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
        {
            PreparationStatus = ex.Message + " A megjelenített javaslat még az eredeti paraméterhivatkozásokat tartalmazza.";
        }
        Cards = suggestions.Select(s => new QuickOptimizationSuggestionViewModel(s, c => _measure(this, c), _cancel)).ToArray();
        OnPropertyChanged(nameof(Cards)); OnPropertyChanged(nameof(IsReady)); OnPropertyChanged(nameof(PreparationStatus)); NotifyMeasurement();
    }
}
