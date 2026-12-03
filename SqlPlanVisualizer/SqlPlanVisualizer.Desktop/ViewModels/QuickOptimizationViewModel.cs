using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using System.IO;
using System.Windows.Input;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public class QuickOptimizationViewModel : ViewModelBase
{
    private readonly SqlRewriteService _rewriteService;
    private IReadOnlyList<SqlRewriteSuggestion> _rewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();
    private readonly FileDialogService _fileDialogService;
    private readonly ITextFileReader _textFileReader;
    private readonly DatabaseSession _databaseSession;
    private string _sqlText = string.Empty;
    private string _statusMessage = "Még nincs elemzési eredmény. Adj meg egy SQL-lekérdezést a Gyors optimalizálás fülön, majd indítsd el az elemzést.";
    private readonly IAnalysisWorkflowService _workflow;
    private readonly IQuickOptimizationMeasurementService? _measurementService;
    private CancellationTokenSource? _measurementCancellation;
    private QuickOptimizationSuggestionViewModel? _measuringCard;
    private long _observedConnectionVersion;
    private bool _isAnalyzing;
    private bool _quickMeasurement;
    private int _sqlVersion;
    private int _selectedTabIndex;
    private int _inputSourceTabIndex;
    public int InputSourceTabIndex { get => _inputSourceTabIndex; set { _inputSourceTabIndex = value; OnPropertyChanged(); } }
    public IReadOnlyList<SqlRewriteSuggestion> RewriteSuggestions
    {
        get => _rewriteSuggestions;
        private set
        {
            _rewriteSuggestions = value;
            SuggestionCards = value.Select(s => new QuickOptimizationSuggestionViewModel(s, MeasureAsync, CancelMeasurement)).ToArray();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasRewriteSuggestions));
            OnPropertyChanged(nameof(SuggestionCards));
            RefreshAvailability();
        }
    }

    public RoutineBrowserViewModel RoutineBrowser { get; }

    public bool HasRewriteSuggestions => RewriteSuggestions.Count > 0;
    public IReadOnlyList<QuickOptimizationSuggestionViewModel> SuggestionCards { get; private set; } = [];
    public bool IsMeasuring => _measurementCancellation is not null;
    public bool CanStartAnalysis => !IsMeasuring && !_isAnalyzing;
    public bool QuickMeasurement
    {
        get => _quickMeasurement;
        set
        {
            if (_quickMeasurement == value || IsMeasuring)
                return;
            _quickMeasurement = value;
            OnPropertyChanged();
        }
    }

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (_selectedTabIndex == value)
                return;
            _selectedTabIndex = value;
            OnPropertyChanged();
        }
    }

    public QuickOptimizationViewModel(FileDialogService fileDialogService, ITextFileReader textFileReader, DatabaseSession databaseSession,
        IAnalysisWorkflowService workflow, SqlRewriteService rewriteService, IQuickOptimizationMeasurementService? measurementService = null, IRoutineCatalogService? routineCatalog = null)
    {
        _fileDialogService = fileDialogService;
        _textFileReader = textFileReader;
        _databaseSession = databaseSession;
        _workflow = workflow;
        _rewriteService = rewriteService;
        _measurementService = measurementService;
        RoutineBrowser = new RoutineBrowserViewModel(routineCatalog ?? new PostgreSqlRoutineCatalogService(), databaseSession);
        _observedConnectionVersion = databaseSession.Version;
        OpenSqlCommand = new AsyncRelayCommand(OpenSqlAsync);
        OptimizeCommand = new AsyncRelayCommand(OptimizeAsync);
    }

    public ICommand OpenSqlCommand
    {
        get;
    }

    public ICommand OptimizeCommand
    {
        get;
    }


    public string SqlText
    {
        get => _sqlText;
        set
        {
            if (_sqlText == value)
                return;

            _sqlText = value ?? string.Empty;
            _sqlVersion++;
            CancelMeasurement();
            RewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();
            StatusMessage = string.IsNullOrWhiteSpace(_sqlText)
                ? "Először adj meg egy SQL-lekérdezést."
                : "Az SQL megváltozott. Indítsd el az elemzést az aktuális javaslatokhoz.";
            SelectedTabIndex = 0;

            OnPropertyChanged();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (_statusMessage == value)
                return;

            _statusMessage = value;
            OnPropertyChanged();
        }
    }

    public string ConnectionSummary
    {
        get
        {
            if (!_databaseSession.HasConfiguration)
                return "Nincs kiválasztott adatbázis-kapcsolat.";

            var options = _databaseSession.GetConnectionDetails().Options;

            return $"{options.Database} · {options.Host}:{options.Port}";
        }
    }

    public void RefreshConnectionStatus()
    {
        RoutineBrowser.RefreshConnection();
        OnPropertyChanged(nameof(ConnectionSummary));
        if (_observedConnectionVersion != _databaseSession.Version)
        {
            _observedConnectionVersion = _databaseSession.Version;
            CancelMeasurement();
            foreach (var card in SuggestionCards)
            {
                card.Comparison = null;
                card.MeasurementStatus = "A kapcsolat megváltozott. Ellenőrizd és mérd újra ezt a változatot.";
            }
            if (HasRewriteSuggestions)
                StatusMessage = "A kapcsolat megváltozott. A korábbi mérések érvényüket vesztették.";
        }
        RefreshAvailability();
    }

    private void RefreshAvailability()
    {
        OnPropertyChanged(nameof(IsMeasuring));
        OnPropertyChanged(nameof(CanStartAnalysis));
        foreach (var card in SuggestionCards)
            card.CanMeasure = CanStartAnalysis && _databaseSession.HasConfiguration && _measurementService is not null;
    }

    public void CancelMeasurement()
    {
        if (_measurementCancellation is null || _measurementCancellation.IsCancellationRequested)
            return;
        _measurementCancellation.Cancel();
        if (_measuringCard is { } card)
        {
            card.CanCancel = false;
            card.MeasurementStatus = "A mérés megszakítása…";
        }
    }

    private async Task MeasureAsync(QuickOptimizationSuggestionViewModel card)
    {
        RefreshConnectionStatus();
        if (!card.CanMeasure || !SuggestionCards.Contains(card) || _measurementService is null)
            return;
        var (options, password) = _databaseSession.GetConnectionDetails();
        int sqlVersion = _sqlVersion;
        long connectionVersion = _databaseSession.Version;
        int pairs = QuickMeasurement ? 3 : 5;
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        _measurementCancellation = cancellation;
        _measuringCard = card;
        card.Comparison = null;
        card.IsMeasuring = card.CanCancel = true;
        card.MeasurementStatus = "Az ellenőrzés és mérés előkészítése…";
        StatusMessage = "Az ellenőrzés és mérés folyamatban van. A részleteket a kiválasztott kártya mutatja.";
        RefreshAvailability();

        bool IsCurrent() => _measurementCancellation == cancellation && sqlVersion == _sqlVersion &&
            connectionVersion == _databaseSession.Version && SuggestionCards.Contains(card);
        var progress = new Progress<string>(message =>
        {
            if (IsCurrent() && !token.IsCancellationRequested)
                card.MeasurementStatus = message;
        });
        try
        {
            var result = await _measurementService.MeasureAsync(card.Suggestion, options, password, pairs, progress, token);
            token.ThrowIfCancellationRequested();
            if (!IsCurrent())
                return;
            card.Comparison = result;
            card.MeasurementStatus = "Az ellenőrzés és mérés befejeződött.";
        }
        catch (OperationCanceledException)
        {
            if (IsCurrent())
                card.MeasurementStatus = token.IsCancellationRequested ? "A mérés megszakítva. Újraindíthatod."
                    : "A mérés túllépte az időkorlátot. Újraindíthatod.";
        }
        catch (RewriteMetadataException ex)
        {
            if (IsCurrent())
                card.MeasurementStatus = $"A mérés nem indítható: {ex.Check.Description}";
        }
        catch (DatabaseOperationException ex)
        {
            if (IsCurrent())
                card.MeasurementStatus = ex.Message;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("QuickOptimization.Measurement", ex);
            if (IsCurrent())
                card.MeasurementStatus = "Az ellenőrzés és mérés nem sikerült. Ellenőrizd a kapcsolatot és a lekérdezést; a részleteket a napló tartalmazza.";
        }
        finally
        {
            if (IsCurrent())
                StatusMessage = $"{SuggestionCards.Count} SQL-változat; {SuggestionCards.Count(c => c.HasMeasurement)} változathoz készült ellenőrzés és mérés. Az értékelés a kártyákon olvasható.";
            card.IsMeasuring = card.CanCancel = false;
            _measurementCancellation = null;
            _measuringCard = null;
            RefreshConnectionStatus();
        }
    }

    private async Task OpenSqlAsync()
    {
        var path = _fileDialogService.SelectSqlFile();

        if (path is null)
            return;

        try
        {
            StatusMessage = "SQL-fájl betöltése…";

            string content = await _textFileReader.ReadAsync(path);

            if (string.IsNullOrWhiteSpace(content))
            {
                StatusMessage = "A kiválasztott fájl üres. A korábbi SQL megmaradt.";
                return;
            }

            SqlText = content;
            StatusMessage =
                $"Betöltve: {Path.GetFileName(path)}. Az SQL beillesztése fülön megtekintheted.";
        }
        catch (UnauthorizedAccessException)
        {
            StatusMessage = "Nincs jogosultság a fájl olvasásához.";
        }
        catch (IOException)
        {
            StatusMessage = "Nem sikerült beolvasni a fájlt. Ellenőrizd, hogy elérhető-e.";
        }
    }

    private async Task OptimizeAsync()
    {
        if (!CanStartAnalysis)
            return;
        RewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();
        SelectedTabIndex = 0;
        if (InputSourceTabIndex == 2)
        {
            try
            {
                SqlText = SqlDisplayFormatter.Format(RoutineBrowser.BuildAnalysisSql());
                InputSourceTabIndex = 0;
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
            {
                StatusMessage = ex.Message;
                return;
            }
        }
        if (string.IsNullOrWhiteSpace(SqlText))
        {
            StatusMessage = "Először adj meg egy SQL-lekérdezést.";
            return;
        }

        if (!_databaseSession.HasConfiguration)
        {
            StatusMessage = "Az optimalizáláshoz válassz adatbázis-kapcsolatot.";
            return;
        }

        string sql = SqlText;
        int version = _sqlVersion;

        StatusMessage = "Az SQL feldolgozása és a szabályok ellenőrzése…";
        _isAnalyzing = true;
        RefreshAvailability();

        try
        {
            var analysis = await _workflow.AnalyzeSqlAsync(sql);

            if (version != _sqlVersion)
            {
                StatusMessage =
                    "Az SQL közben megváltozott. Indítsd újra az elemzést.";
                return;
            }

            if (!analysis.Summary.IsSuccess)
            {
                StatusMessage =
                    $"Az SQL nem dolgozható fel: {analysis.Summary.ErrorMessage}";
                return;
            }

            if (analysis.Summary.Statements.Count == 0)
            {
                StatusMessage = "A szöveg nem tartalmaz elemezhető SQL-utasítást.";
                return;
            }

            if (analysis.Summary.Statements.Count != 1)
            {
                StatusMessage = "Az elemzés elkészült, de az automatikus átíráshoz most egyetlen SQL-utasítást adj meg.";
                return;
            }

            var statement = analysis.Summary.Statements[0];
            if (statement.StatementType != "SELECT")
            {
                StatusMessage = "Az automatikus átírás jelenleg SELECT lekérdezésekhez érhető el.";
                return;
            }

            StatusMessage = "Az átírási lehetőségek összegyűjtése…";
            var suggestions = await Task.Run(() => _rewriteService.SuggestCombinedStatement(sql, statement));

            if (version != _sqlVersion)
            {
                StatusMessage = "Az SQL közben megváltozott. Indítsd újra az elemzést.";
                return;
            }

            RewriteSuggestions = suggestions;
            StatusMessage = suggestions.Count == 0
                ? "Az elemzés elkészült. A jelenlegi szabályok és rendelkezésre álló adatok alapján nem készült átírási javaslat."
                : $"Az elemzés elkészült. {analysis.Findings.Count} megfigyelés és {suggestions.Count} SQL-változat készült. Eredményellenőrzés és mérés még nem történt.";
            SelectedTabIndex = 1;
        }
        catch (Exception ex)
        {
            SqlPlanVisualizer.Infrastructure.Diagnostics.DiagnosticLog.Default
                .Write("QuickOptimization.SqlAnalysis", ex);

            StatusMessage = version == _sqlVersion
                ? "Az SQL elemzése nem sikerült. A részleteket a napló tartalmazza."
                : "Az SQL közben megváltozott. Indítsd újra az elemzést.";
        }
        finally
        {
            _isAnalyzing = false;
            RefreshAvailability();
        }
    }
}
