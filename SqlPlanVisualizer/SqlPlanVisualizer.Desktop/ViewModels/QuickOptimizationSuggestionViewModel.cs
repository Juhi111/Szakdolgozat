using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Models;
using CommunityToolkit.Mvvm.Input;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Egy javaslatkártya parancsai és az adott változathoz tartozó mérési eredmény.</summary>
public sealed partial class QuickOptimizationSuggestionViewModel : ObservableObject
{
    private SqlRewriteComparison? _comparison;
    private string _measurementStatus = "Az ellenőrzés és mérés még nem indult el.";
    private bool _canMeasure;
    private bool _isMeasuring;
    private bool _canCancel;
    /// <summary>A javaslathoz mérési és exportparancsokat rendel; az offline kártya nem kínál élő mérést.</summary>
    public QuickOptimizationSuggestionViewModel(SqlRewriteSuggestion suggestion, Func<QuickOptimizationSuggestionViewModel, Task> measure, Action cancel,
        Func<string, string?>? selectSqlSavePath = null, bool offline = false)
    {
        Suggestion = suggestion;
        IsOffline = offline;
        if (offline) _measurementStatus = "Offline javaslat: az eredményegyezés és a gyorsulás adatbázis-kapcsolat nélkül nem ellenőrizhető.";
        MeasureCommand = new AsyncRelayCommand(() => measure(this));
        CancelCommand = new RelayCommand(cancel);
        InitializeSqlExport(selectSqlSavePath);
    }

    public SqlRewriteSuggestion Suggestion { get; }
    public bool IsOffline { get; }
    public bool SupportsMeasurement => !IsOffline;
    public ICommand MeasureCommand { get; }
    public ICommand CancelCommand { get; }
    public bool CanMeasure { get => _canMeasure; internal set { SetProperty(ref _canMeasure, value); } }
    public bool IsMeasuring { get => _isMeasuring; internal set { SetProperty(ref _isMeasuring, value); } }
    public bool CanCancel { get => _canCancel; internal set { SetProperty(ref _canCancel, value); } }
    public string MeasurementStatus { get => _measurementStatus; internal set { SetProperty(ref _measurementStatus, value); } }

    // A mérési eredmény cseréjekor minden belőle számolt feliratot és táblázatot frissíteni kell.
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
            OnPropertyChanged(nameof(MeasurementSamples));
        }
    }

    public bool HasMeasurement => Comparison?.Execution is not null;
    // Zöld jelölés csak nem üres, egyező eredmény mellett, az adott körben mért rövidebb időre jár.
    public IReadOnlyList<MeasurementSample> MeasurementSamples
    {
        get
        {
            if (Comparison?.Execution is not { } report)
                return [];
            bool matchingRows = report.ResultCheck is { Status: ResultCheckStatus.MatchingRows, OriginalRows: > 0 } check &&
                check.OriginalRows == check.SuggestedRows;
            return report.Benchmark.Samples.Select(sample => new MeasurementSample(sample.Round,
                sample.OriginalMilliseconds, sample.SuggestedMilliseconds,
                matchingRows && sample.SuggestedMilliseconds > 0 && sample.SuggestedMilliseconds < sample.OriginalMilliseconds)).ToArray();
        }
    }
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
    /// <summary>A mediánok százalékos eltérését fogalmazza meg; üres vagy nem értékelhető mérésből nem állít gyorsulást.</summary>
    public string TimingSummary
    {
        get
        {
            if (Comparison?.Execution is not { } report)
                return string.Empty;
            if (report.ResultCheck.BothEmpty)
                return "Üres eredményekből nem értékeljük a gyorsulást. Próbálj találatot adó értékeket.";
            var benchmark = report.Benchmark;
            if (!benchmark.TryGetChangePercent(out double change))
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
            if (report.ResultCheck.BothEmpty)
                return "Üres eredmény";
            var benchmark = report.Benchmark;
            if (!benchmark.TryGetChangePercent(out double change))
                return "Nem értékelhető";
            return Math.Round(Math.Abs(change), 1) == 0 ? "Közel azonos"
                : $"{Math.Abs(change):N1}%-kal {(change < 0 ? "rövidebb" : "hosszabb")}";
        }
    }

    public sealed record MeasurementSample(int Round, double OriginalMilliseconds, double SuggestedMilliseconds, bool IsSuggestedFaster);
}
