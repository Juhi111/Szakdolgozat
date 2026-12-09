using System.Windows.Input;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Commands;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Egy javaslatkártya parancsai és az adott változathoz tartozó mérési eredmény.</summary>
public sealed class QuickOptimizationSuggestionViewModel : ViewModelBase
{
    private SqlRewriteComparison? _comparison;
    private string _measurementStatus = "Az ellenőrzés és mérés még nem indult el.";
    private bool _canMeasure;
    private bool _isMeasuring;
    private bool _canCancel;
    private bool _canPreviewRoutine, _canApplyRoutine, _showRoutinePreview, _isApplyingRoutine;
    private bool _routineUpdateSucceeded, _routineUpdateFinished;
    private string _routineUpdateStatus = "Az alkalmazáshoz előbb ellenőrizd és mérd meg ezt a változatot.";

    public QuickOptimizationSuggestionViewModel(SqlRewriteSuggestion suggestion, Func<QuickOptimizationSuggestionViewModel, Task> measure, Action cancel,
        RoutineUpdateRequest? update = null, string target = "", Action<QuickOptimizationSuggestionViewModel>? preview = null,
        Func<QuickOptimizationSuggestionViewModel, Task>? apply = null, Action? cancelUpdate = null)
    {
        Suggestion = suggestion;
        MeasureCommand = new AsyncRelayCommand(() => measure(this));
        CancelCommand = new AsyncRelayCommand(() => { cancel(); return Task.CompletedTask; });
        RoutineUpdate = update;
        RoutineTarget = target;
        PreviewRoutineCommand = new AsyncRelayCommand(() => { preview?.Invoke(this); return Task.CompletedTask; });
        ApplyRoutineCommand = new AsyncRelayCommand(() => apply?.Invoke(this) ?? Task.CompletedTask);
        CancelRoutineCommand = new AsyncRelayCommand(() => { cancelUpdate?.Invoke(); return Task.CompletedTask; });
    }

    public SqlRewriteSuggestion Suggestion { get; }
    public ICommand MeasureCommand { get; }
    public ICommand CancelCommand { get; }
    public RoutineUpdateRequest? RoutineUpdate { get; }
    public string RoutineTarget { get; }
    public bool HasRoutineUpdate => RoutineUpdate is not null;
    public bool RoutineUpdateFinished { get => _routineUpdateFinished; internal set { _routineUpdateFinished = value; OnPropertyChanged(); OnPropertyChanged(nameof(RoutineApplyButtonText)); } }
    public bool RoutineUpdateSucceeded { get => _routineUpdateSucceeded; internal set { _routineUpdateSucceeded = value; OnPropertyChanged(); OnPropertyChanged(nameof(RoutineApplyButtonText)); } }
    public string RoutineApplyButtonText => IsApplyingRoutine ? "Mentés folyamatban…"
        : RoutineUpdateFinished ? RoutineUpdateSucceeded ? "Módosítás mentve" : "Módosítás lezárva" : "Alkalmazás az adatbázison";
    public ICommand PreviewRoutineCommand { get; }
    public ICommand ApplyRoutineCommand { get; }
    public ICommand CancelRoutineCommand { get; }
    public bool CanPreviewRoutine { get => _canPreviewRoutine; internal set { _canPreviewRoutine = value; OnPropertyChanged(); } }
    public bool CanApplyRoutine { get => _canApplyRoutine; internal set { _canApplyRoutine = value; OnPropertyChanged(); } }
    public bool ShowRoutinePreview { get => _showRoutinePreview; internal set { _showRoutinePreview = value; OnPropertyChanged(); } }
    public bool IsApplyingRoutine { get => _isApplyingRoutine; internal set { _isApplyingRoutine = value; OnPropertyChanged(); OnPropertyChanged(nameof(RoutineApplyButtonText)); } }
    public string RoutineUpdateStatus { get => _routineUpdateStatus; internal set { _routineUpdateStatus = value; OnPropertyChanged(); } }
    public bool CanMeasure { get => _canMeasure; internal set { _canMeasure = value; OnPropertyChanged(); } }
    public bool IsMeasuring { get => _isMeasuring; internal set { _isMeasuring = value; OnPropertyChanged(); } }
    public bool CanCancel { get => _canCancel; internal set { _canCancel = value; OnPropertyChanged(); } }
    public string MeasurementStatus { get => _measurementStatus; internal set { _measurementStatus = value; OnPropertyChanged(); } }

    public SqlRewriteComparison? Comparison
    {
        get => _comparison;
        internal set
        {
            _comparison = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasMeasurement));
            OnPropertyChanged(nameof(VerificationSummary));
            OnPropertyChanged(nameof(OriginalTime));
            OnPropertyChanged(nameof(SuggestedTime));
            OnPropertyChanged(nameof(TimeChange));
            OnPropertyChanged(nameof(TimingSummary));
        }
    }

    public bool HasMeasurement => Comparison?.Execution is not null;
    public string VerificationSummary => Comparison?.Execution?.ResultCheck switch
    {
        { BothEmpty: true } => "Mindkét eredmény üres – érdemi egyezés nem igazolható.",
        { Status: ResultCheckStatus.MatchingRows } => "A sorok és ismétlődéseik megegyeztek a vizsgált adatokon.",
        { Status: ResultCheckStatus.Different } => "Az eredmények eltérnek – az eltérés okát tisztázni kell.",
        { Status: ResultCheckStatus.Inconclusive } => "Az eredményazonosság ellenőrzése nem adott biztos eredményt.",
        _ => "Az eredményazonosság még nincs ellenőrizve."
    };
    public string OriginalTime => Comparison?.Execution is { } report ? $"{report.Benchmark.OriginalMedian:N3} ms" : "—";
    public string SuggestedTime => Comparison?.Execution is { } report ? $"{report.Benchmark.SuggestedMedian:N3} ms" : "—";
    public string TimingSummary
    {
        get
        {
            if (Comparison?.Execution is not { } report)
                return string.Empty;
            var benchmark = report.Benchmark;
            double change = (benchmark.SuggestedMedian / benchmark.OriginalMedian - 1) * 100;
            if (benchmark.OriginalMedian <= 0 || benchmark.SuggestedMedian <= 0 || !double.IsFinite(change))
                return "A mért futásidők változása nem értékelhető.";
            return Math.Round(Math.Abs(change), 1) == 0 ? "A két változat mért futásideje közel azonos."
                : $"A javasolt változat futási ideje ebben a mérésben {Math.Abs(change):N1}%-kal {(change < 0 ? "csökkent" : "nőtt")}.";
        }
    }
    public string TimeChange
    {
        get
        {
            if (Comparison?.Execution is not { } report)
                return "—";
            var benchmark = report.Benchmark;
            double change = (benchmark.SuggestedMedian / benchmark.OriginalMedian - 1) * 100;
            if (benchmark.OriginalMedian <= 0 || benchmark.SuggestedMedian <= 0 || !double.IsFinite(change))
                return "Nem értékelhető";
            return Math.Round(Math.Abs(change), 1) == 0 ? "Közel azonos"
                : $"{Math.Abs(change):N1}%-kal {(change < 0 ? "rövidebb" : "hosszabb")}";
        }
    }
}
