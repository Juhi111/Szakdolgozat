using System.Windows.Input;
using SqlPlanVisualizer.Core.Models;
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

    public QuickOptimizationSuggestionViewModel(SqlRewriteSuggestion suggestion, Func<QuickOptimizationSuggestionViewModel, Task> measure, Action cancel)
    {
        Suggestion = suggestion;
        MeasureCommand = new AsyncRelayCommand(() => measure(this));
        CancelCommand = new AsyncRelayCommand(() => { cancel(); return Task.CompletedTask; });
    }

    public SqlRewriteSuggestion Suggestion { get; }
    public ICommand MeasureCommand { get; }
    public ICommand CancelCommand { get; }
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
