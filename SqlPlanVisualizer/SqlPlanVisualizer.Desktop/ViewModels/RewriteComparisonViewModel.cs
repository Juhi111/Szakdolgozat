using SqlPlanVisualizer.Infrastructure.Diagnostics;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Npgsql;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Egy összegző ablak javaslatainak tervlekérését és összehasonlítását kezeli.</summary>
public sealed class RewriteComparisonViewModel : ViewModelBase
{
    private readonly Dictionary<SqlRewriteSuggestion, SqlRewriteComparison> _results = new(ReferenceEqualityComparer.Instance);
    private readonly CombinedAnalysisResult _original;
    private readonly DatabaseSession _session;
    private readonly SqlRewriteComparisonService _service;
    private readonly Func<bool> _confirm;
    private readonly Func<int, bool> _confirmSteps;
    private CancellationTokenSource? _cancellation;
    private SqlRewriteSuggestion? _selectedSuggestion;
    private bool _isBusy;
    private string _status = "Válassz javaslatot. Az eredeti terv megmarad; a lekért javaslatot külön elemezzük.";
    private SqlRewriteComparison? _comparison;

    public RewriteComparisonViewModel(CombinedAnalysisResult original, IReadOnlyList<SqlRewriteSuggestion> suggestions,
        DatabaseSession session, SqlRewriteComparisonService service, Func<bool>? confirm = null, Func<int, bool>? confirmSteps = null)
    {
        _original = original;
        Suggestions = suggestions;
        _session = session;
        _service = service;
        _confirm = confirm ?? (() => MessageBox.Show("Az eredeti és a javasolt SQL is többször lefut: eredményellenőrzés, egy bemelegítő pár és a kiválasztott számú mérési pár következik. " +
            "A futtatások egymás után történnek. Ez az adatbázist terheli. Ellenőrizted az átírás feltételeit, és elindítod?", "Javaslat futtatása",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);
        _confirmSteps = confirmSteps ?? (count => MessageBox.Show($"A {count} módosítást külön megmérjük: lépésenként eredményellenőrzés, bemelegítés és {MeasurementPairs} mérési pár fut. Ez több percig tarthat. Elindítod?",
            "Módosítások külön mérése", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);
        MeasureStepsCommand = new AsyncRelayCommand(MeasureStepsAsync);
        _selectedSuggestion = suggestions.FirstOrDefault();
        MetadataCheck = ReadSnapshotCheck(_selectedSuggestion);
        CheckMetadataCommand = new AsyncRelayCommand(CheckMetadataAsync);
        EstimatedCommand = new AsyncRelayCommand(() => FetchAsync(false));
        ActualCommand = new AsyncRelayCommand(() => FetchAsync(true));
        ExportCommand = new AsyncRelayCommand(ExportAsync);
        CancelCommand = new AsyncRelayCommand(() => { Cancel(); return Task.CompletedTask; });
    }

    private RewriteMetadataCheck _metadataCheck = RewriteMetadataCheck.NotChecked();
    public RewriteMetadataCheck MetadataCheck
    {
        get => _metadataCheck;
        private set
        {
            _metadataCheck = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanMeasureSteps));
            OnPropertyChanged(nameof(StepsUnavailableReason));
            OnPropertyChanged(nameof(DisplayedResultLabel));
        }
    }
    public ICommand CheckMetadataCommand
    {
        get;
    }
    public async Task CheckMetadataAsync()
    {
        if (IsBusy || SelectedSuggestion is null)
            return;
        MetadataCheck = RewriteMetadataCheck.NotChecked();
        if (!_session.HasConfiguration)
        {
            Status = "Metaadat-ellenőrzéshez válassz adatbázis-kapcsolatot.";
            return;
        }
        IsBusy = true;
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        try
        {
            var connection = _session.GetConnectionDetails();
            Status = "Az oszlop metaadatainak lekérése…";
            var check = await _service.CheckMetadataAsync(_original, SelectedSuggestion, connection.Options, connection.Password, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            MetadataCheck = check;
            Status = string.Empty;
        }
        catch (OperationCanceledException) { Status = "A metaadat-ellenőrzést megszakítottuk."; }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            DiagnosticLog.Default.Write("RewriteComparisonViewModel", ex);
            Status = ex.Message;
        }
        finally { _cancellation = null; IsBusy = false; }
    }

    public bool QuickMeasurement
    {
        get; set;
    }
    public int MeasurementPairs => QuickMeasurement ? 3 : 5;
    private IProgress<string> MeasurementProgress()
    {
        var run = _cancellation;
        return new Progress<string>(message => { if (IsBusy && ReferenceEquals(run, _cancellation) && run?.IsCancellationRequested == false) Status = message; });
    }
    public IReadOnlyList<SqlRewriteSuggestion> Suggestions
    {
        get;
    }
    public ICommand MeasureStepsCommand
    {
        get;
    }
    public bool CanMeasureSteps => CanStart && ReferenceEquals(Comparison?.Suggestion, SelectedSuggestion) && Comparison?.Execution is not null;
    public string StepsUnavailableReason => IsBusy ? "Művelet van folyamatban."
        : SelectedSuggestion is null ? "Válassz SQL-változatot."
        : MetadataCheck.BlocksExecution ? "Egy alkalmazási előfeltétel nem teljesül."
        : !ReferenceEquals(Comparison?.Suggestion, SelectedSuggestion) || Comparison?.Execution is null ? "Előbb indíts Ellenőrzés és ismételt mérés műveletet ehhez a változathoz." : "";
    public string DisplayedResultLabel => Comparison is null ? "Ehhez a változathoz még nincs eredmény."
        : (ReferenceEquals(Comparison.Suggestion, SelectedSuggestion) ? "Megjelenített eredmény: " : "Korábbi eredmény látható — az újonnan kiválasztott változat még nincs megmérve: ") + Comparison.Suggestion.DisplayName + (IsBusy ? " (frissítés folyamatban)" : "");
    public async Task MeasureStepsAsync()
    {
        if (!CanMeasureSteps || !_session.HasConfiguration)
            return;
        var suggestion = SelectedSuggestion!;
        if (suggestion.IsExperimental && !ConfirmExperimental(suggestion))
            return;
        int stepCount = SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting.ExperimentalRewriteService.MeasurementSteps(suggestion).Count;
        if (!_confirmSteps(stepCount))
            return;
        IsBusy = true;
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;

        try
        {
            var connection = _session.GetConnectionDetails();
            Status = $"A {stepCount} módosítás külön mérése folyamatban…";
            var measurements = await _service.MeasureStepsAsync(_original, suggestion, connection.Options, connection.Password, cancellation.Token, MeasurementPairs, MeasurementProgress());
            cancellation.Token.ThrowIfCancellationRequested();
            Comparison = Comparison! with
            {
                StepMeasurements = measurements
            };
            Status = "A módosítások külön mérése elkészült. Minden lépést az előző változatához hasonlítottunk.";
        }
        catch (OperationCanceledException) { Status = "A lépésenkénti mérést megszakítottuk vagy lejárt az időkerete. Részleges lépéslista nem készült."; }
        catch (RewriteMetadataException ex) { MetadataCheck = ex.Check; Status = ex.Check.Message; }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException or ArgumentException or JsonException)
        {
            DiagnosticLog.Default.Write("MeasureRewriteSteps", ex);
            Status = "A lépésenkénti mérés nem fejeződött be. A teljes javaslat korábbi összehasonlítása megmaradt.";
        }
        finally { _cancellation = null; IsBusy = false; }
    }

    public ICommand EstimatedCommand
    {
        get;
    }
    public ICommand ActualCommand
    {
        get;
    }
    public ICommand ExportCommand
    {
        get;
    }
    public bool CanExport => Comparison is not null && !IsBusy;
    private Task ExportAsync()
    {
        var snapshot = Comparison;
        return CanExport && snapshot is not null ? new PdfExportService().ExportComparisonToPdfAsync(snapshot) : Task.CompletedTask;
    }
    public ICommand CancelCommand
    {
        get;
    }
    public ObservableCollection<ComparisonMetric> Metrics { get; } = new();
    public SqlRewriteComparison? Comparison
    {
        get => _comparison; private set
        {
            _comparison = value;
            if (value is not null)
                _results[value.Suggestion] = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OriginalRoots));
            OnPropertyChanged(nameof(SuggestedRoots));
            OnPropertyChanged(nameof(CanExport));
            OnPropertyChanged(nameof(CanMeasureSteps));
            OnPropertyChanged(nameof(StepsUnavailableReason));
            OnPropertyChanged(nameof(DisplayedResultLabel));
        }
    }
    public IEnumerable<PlanNode> OriginalRoots => Comparison is null ? Array.Empty<PlanNode>() : new[] { Comparison.ComparisonOriginalPlan.Root };
    public IEnumerable<PlanNode> SuggestedRoots => Comparison is null ? Array.Empty<PlanNode>() : new[] { Comparison.SuggestedPlan.Root };
    public bool IsBusy
    {
        get => _isBusy; private set
        {
            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStart));
            OnPropertyChanged(nameof(CanSelect));
            OnPropertyChanged(nameof(CanExport));
            OnPropertyChanged(nameof(CanMeasureSteps));
            OnPropertyChanged(nameof(StepsUnavailableReason));
            OnPropertyChanged(nameof(DisplayedResultLabel));
        }
    }
    public bool CanSelect => !IsBusy;
    public bool CanStart => !IsBusy && SelectedSuggestion is not null && !MetadataCheck.BlocksExecution;
    public string Status
    {
        get => _status; private set
        {
            _status = value;
            OnPropertyChanged();
        }
    }
    public SqlRewriteSuggestion? SelectedSuggestion
    {
        get => _selectedSuggestion;
        set
        {
            if (IsBusy || ReferenceEquals(value, _selectedSuggestion))
                return;
            _selectedSuggestion = value;
            MetadataCheck = ReadSnapshotCheck(value);
            if (value is not null && _results.TryGetValue(value, out var cached))
            {
                Comparison = cached;
                AddMetrics(cached);
            }
            Status = value is null ? "Válassz változatot; a korábbi eredmény megmaradt." : _results.ContainsKey(value) ? "A változat korábbi eredménye visszatöltve." : "Ehhez a változathoz még nincs mérés. A korábbi eredményt az új mérés befejezéséig megtartjuk.";
            OnPropertyChanged(nameof(DisplayedResultLabel));
            OnPropertyChanged(nameof(StepsUnavailableReason));
            OnPropertyChanged(nameof(CanMeasureSteps));
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanStart));
        }
    }
    private RewriteMetadataCheck ReadSnapshotCheck(SqlRewriteSuggestion? suggestion)
    {
        if (suggestion is { AppliedSteps.Count: > 0 })
        {
            var checks = suggestion.AppliedSteps.Select(ReadSnapshotCheck).ToArray();
            var failed = checks.FirstOrDefault(c => c.BlocksExecution);
            return failed ?? RewriteMetadataCheck.NotChecked("Az összevont javaslat minden módosításának feltételeit ellenőrizzük a terv lekérése előtt.");
        }
        if (suggestion?.RequiresRelationalMetadata == true)
            return RewriteMetadataCheck.NotChecked("A javaslat a lekért kulcs- és NULL-adatokra épül. Futtatás előtt friss adatbázisadatokkal újra ellenőrizzük.");
        if (suggestion?.MetadataRequirement is not { } requirement || _original.DatabaseMetadata is not { } report)
            return RewriteMetadataCheck.NotChecked("A szükséges feltételt a terv lekérése előtt automatikusan ellenőrizzük.");
        var sourceSchema = _original.Pair.Plan.Origin?.Schema;
        var candidates = report.Tables.Select(t => t.Metadata).Where(t => t.Table == requirement.Column.Table);
        var table = requirement.Column.Schema is string schema ? candidates.FirstOrDefault(t => t.Schema == schema)
            : candidates.FirstOrDefault(t => t.Schema == "pg_catalog") ?? candidates.FirstOrDefault(t => t.Schema == sourceSchema);
        var item = table?.Columns.FirstOrDefault(c => c.Name == requirement.Column.Column);
        var column = item is null || table is null ? null : new DatabaseColumnMetadata(table.Schema, table.Table, item.Name, item.TypeSchema, item.TypeName, item.DisplayType, item.IsDomain, item.IsNullable);
        return SqlPlanVisualizer.Core.Analysis.RewriteMetadataEvaluator.Evaluate(requirement.Type, column) with
        {
            CheckedAt = report.CapturedAt,
            Source = report.Source
        };
    }

    private static bool ConfirmExperimental(SqlRewriteSuggestion suggestion) => MessageBox.Show(suggestion.Explanation + "\n\n" + suggestion.Preconditions + "\n\nElindítod a kiválasztott kísérleti változat tervlekérését vagy mérését?", "Kísérleti SQL-változat", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public void Cancel() => _cancellation?.Cancel();

    public async Task FetchAsync(bool analyze)
    {
        if (!CanStart)
            return;
        if (!_session.HasConfiguration)
        {
            Status = "Először válassz adatbázis-kapcsolatot.";
            return;
        }
        var suggestion = SelectedSuggestion!;
        IsBusy = true;
        try
        {
            var connection = _session.GetConnectionDetails();
            SqlRewriteComparisonService.ValidateSource(_original, suggestion, connection.Options);
            if (suggestion.IsExperimental && !ConfirmExperimental(suggestion))
            {
                Status = "A kísérleti változatot nem futtattuk.";
                return;
            }
            if (analyze && !_confirm())
            {
                Status = "A mérést nem indítottuk el.";
                return;
            }
            using var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            Status = analyze ? $"Eredményellenőrzés és {MeasurementPairs} mérési pár futtatása…" : "A javaslat becsült tervének lekérése…";
            var result = await _service.CompareAsync(_original, suggestion, connection.Options, connection.Password, analyze, cancellation.Token, MeasurementPairs, MeasurementProgress());
            cancellation.Token.ThrowIfCancellationRequested();
            MetadataCheck = result.MetadataCheck;
            Comparison = result;
            AddMetrics(result);
            Status = "Az összehasonlítás elkészült.";
        }
        catch (OperationCanceledException) { Status = "Az összehasonlítást megszakítottuk, vagy lejárt az időkerete. Részleges mérésből nem készült értékelés."; }
        catch (SqlPlanVisualizer.Core.Models.Database.DatabaseOperationException ex) { Status = ex.Message; }
        catch (RewriteMetadataException ex)
        {
            DiagnosticLog.Default.Write("RewriteComparisonViewModel", ex);
            MetadataCheck = ex.Check;
            Status = string.Empty;
        }
        catch (InvalidOperationException ex)
        {
            DiagnosticLog.Default.Write("RewriteComparisonViewModel", ex);
            Status = ex.Message;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or JsonException or ArgumentException)
        {
            DiagnosticLog.Default.Write("RewriteComparisonViewModel", ex);
            Status = "Nem sikerült lekérni vagy feldolgozni a javaslat tervét. Ellenőrizd a kapcsolatot, a jogosultságot és az SQL alkalmazhatóságát.";
        }
        finally { _cancellation = null; IsBusy = false; }
    }

    private void AddMetrics(SqlRewriteComparison result)
    {
        Metrics.Clear();
        var before = result.ComparisonOriginalPlan;
        var after = result.SuggestedPlan;
        Metrics.Add(new("Terv módja", Mode(before.Origin?.Mode), Mode(after.Origin?.Mode)));
        Metrics.Add(new("Tervezési idő (ms)", Number(before.PlanningTime), Number(after.PlanningTime)));
        if (result.Execution is { } execution)
        {
            var benchmark = execution.Benchmark;
            Metrics.Add(new("Végrehajtási idő – medián (ms)", Number(benchmark.OriginalMedian), Number(benchmark.SuggestedMedian)));
            Metrics.Add(new("Legkisebb–legnagyobb idő (ms)", $"{benchmark.Samples.Min(s => s.OriginalMilliseconds):N3}–{benchmark.Samples.Max(s => s.OriginalMilliseconds):N3}", $"{benchmark.Samples.Min(s => s.SuggestedMilliseconds):N3}–{benchmark.Samples.Max(s => s.SuggestedMilliseconds):N3}"));
            Metrics.Add(new("Mért futtatások (bemelegítés nélkül)", benchmark.Samples.Count.ToString(), benchmark.Samples.Count.ToString()));
        }
        else
            Metrics.Add(new("Végrehajtási idő (ms)", Number(before.ExecutionTime), Number(after.ExecutionTime)));
        Metrics.Add(new("Gyökér becsült teljes költsége", Number(before.Root.TotalCost), Number(after.Root.TotalCost)));
        Metrics.Add(new("Gyökér tényleges sorai / végrehajtás", Number(before.Root.ActualRows), Number(after.Root.ActualRows)));
        Metrics.Add(new("SQL-találatok száma", result.Original.SqlFindings.Count.ToString(), result.SqlFindings.Count.ToString()));
        Metrics.Add(new("Tervtalálatok száma", result.ComparisonOriginalFindings.Count.ToString(), result.PlanFindings.Count.ToString()));
    }
    private static string Mode(PlanCaptureMode? mode) => mode switch { PlanCaptureMode.Actual => "Mért", PlanCaptureMode.Estimated => "Becsült", _ => "Ismeretlen" };
    private static string Number(double? value) => value is double number && double.IsFinite(number) ? number.ToString("N3") : "Nincs adat";
}

public sealed record ComparisonMetric(string Name, string Original, string Suggested);
