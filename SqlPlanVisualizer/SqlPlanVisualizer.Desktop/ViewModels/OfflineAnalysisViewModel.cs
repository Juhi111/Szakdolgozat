using CommunityToolkit.Mvvm.ComponentModel;
using System.IO;
using System.Windows.Input;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using CommunityToolkit.Mvvm.Input;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>Önálló fájlbemenetek; nem függ adatbázis-szolgáltatástól vagy a fő SQL-szerkesztőtől.</summary>
public sealed class OfflineAnalysisViewModel : ObservableObject
{
    private readonly IAnalysisWorkflowService _workflow;
    private readonly ITextFileReader _reader;
    private readonly Func<string?> _selectJson, _selectSql;
    private readonly SqlRewriteService _rewriteService;
    private readonly Action<CombinedAnalysisResult, IReadOnlyList<SqlRewriteSuggestion>> _show;
    private readonly Action _clear;
    private CancellationTokenSource? _cancellation;
    private int _revision;
    private int _jsonLoad, _sqlLoad;
    private bool _isLoadingJson, _isLoadingSql;
    private ExecutionPlan? _selectedPlan;
    private SqlStatementSummary? _selectedStatement;
    private bool _pairConfirmed;
    private string _sqlText = "";
    /// <summary>A fájlbemeneteket a helyi elemzőhöz kapcsolja; a kész eredmény megjelenítését visszahívás adja a fő munkaterületnek.</summary>
    public OfflineAnalysisViewModel(IAnalysisWorkflowService workflow, ITextFileReader reader, Func<string?> selectJson,
        Func<string?> selectSql, SqlRewriteService rewriteService, Action<CombinedAnalysisResult, IReadOnlyList<SqlRewriteSuggestion>> show, Action clear)
    {
        _workflow = workflow; _reader = reader; _selectJson = selectJson; _selectSql = selectSql; _rewriteService = rewriteService; _show = show; _clear = clear;
        OpenJsonCommand = new AsyncRelayCommand(OpenJsonAsync);
        OpenSqlCommand = new AsyncRelayCommand(OpenSqlAsync);
        AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync);
        ClearSqlCommand = new RelayCommand(ClearSql);
        CancelCommand = new RelayCommand(Cancel);
    }
    public Func<CombinedAnalysisResult, string, Task>? RecordAnalysis { get; set; }
    public ICommand OpenJsonCommand { get; }
    public ICommand OpenSqlCommand { get; }
    public ICommand AnalyzeCommand { get; }
    public ICommand ClearSqlCommand { get; }
    public ICommand CancelCommand { get; }
    public IReadOnlyList<ExecutionPlan> Plans { get; private set; } = [];
    public IReadOnlyList<SqlStatementSummary> Statements { get; private set; } = [];
    public string JsonFileName { get; private set; } = "Nincs betöltött JSON-fájl.";
    public string SqlFileName { get; private set; } = "Nincs SQL-fájl; önálló tervelemzés készül.";
    public string Status { get; private set; } = "Tölts be EXPLAIN JSON-t. SQL-fájlt akkor adj meg, ha a tervvel együtt szeretnéd elemezni.";
    public bool IsBusy { get; private set; }
    public bool IsLoading => _isLoadingJson || _isLoadingSql;
    public bool HasSql => !string.IsNullOrWhiteSpace(_sqlText);
    public bool CanAnalyze => !IsBusy && !IsLoading && SelectedPlan is not null && (!HasSql || SelectedStatement is not null && PairConfirmed);
    public string SourceDescription => SelectedPlan?.Origin?.Description ?? JsonFileName;
    public string PlanModeDescription => SelectedPlan?.Origin?.Mode switch { PlanCaptureMode.Actual => "Mért terv (ANALYZE-adatok találhatók benne).", PlanCaptureMode.Estimated => "Becsült terv; nincs mért futásidő.", _ => "A terv mérési módja nem állapítható meg." };
    public ExecutionPlan? SelectedPlan
    {
        get => _selectedPlan;
        set
        {
            if (ReferenceEquals(value, _selectedPlan)) return;
            _selectedPlan = value is not null && Plans.Contains(value) ? value : null;
            Invalidate();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SourceDescription));
            OnPropertyChanged(nameof(PlanModeDescription));
        }
    }
    public SqlStatementSummary? SelectedStatement
    {
        get => _selectedStatement;
        set
        {
            if (ReferenceEquals(value, _selectedStatement)) return;
            _selectedStatement = value is not null && Statements.Contains(value) ? value : null;
            Invalidate();
            OnPropertyChanged();
            OnPropertyChanged(nameof(SqlPreview));
        }
    }
    public bool PairConfirmed
    {
        get => _pairConfirmed;
        set
        {
            if (value == _pairConfirmed) return;
            _revision++;
            Cancel();
            _clear();
            _pairConfirmed = value && HasSql && SelectedPlan is not null && SelectedStatement is not null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanAnalyze));
        }
    }
    public string SqlPreview => SelectedStatement is { } statement ? StatementText(_sqlText, statement) : _sqlText;

    public Task OpenJsonAsync()
    {
        var path = _selectJson();
        return path is null ? Task.CompletedTask : LoadJsonAsync(path);
    }
    public Task OpenSqlAsync()
    {
        var path = _selectSql();
        return path is null ? Task.CompletedTask : LoadSqlAsync(path);
    }
    /// <summary>Fájlból tervmodelleket olvas és felismeri a becsült/mért módot; egy újabb betöltés elavulttá teszi a választ.</summary>
    public async Task LoadJsonAsync(string path)
    {
        int request = ++_jsonLoad;
        _isLoadingJson = true;
        Invalidate();
        Plans = [];
        _selectedPlan = null;
        JsonFileName = Path.GetFileName(path);
        NotifySources();
        SetStatus("EXPLAIN JSON betöltése…");
        try
        {
            string json = await _reader.ReadAsync(path);
            if (request != _jsonLoad) return;
            var origin = new PlanOrigin { Source = PlanSourceKind.JsonFile, FileName = Path.GetFileName(path), CapturedAt = DateTimeOffset.UtcNow };
            var parsed = _workflow.ParsePlans(json, origin);
            if (parsed.Count == 0) throw new FormatException("A JSON nem tartalmaz végrehajtási tervet.");
            Plans = parsed.Select(p => new ExecutionPlan(p.PlanIndex, p.Root)
            {
                PlanningTime = p.PlanningTime,
                ExecutionTime = p.ExecutionTime,
                JitTime = p.JitTime,
                Origin = origin with { Mode = DetectMode(p) }
            }).ToArray();
            _selectedPlan = Plans.Count == 1 ? Plans[0] : null;
            SetStatus(Plans.Count == 1 ? "A terv betöltve. Indítsd el az offline elemzést." : $"{Plans.Count} terv betöltve. Válaszd ki az elemezni kívánt tervet.");
        }
        catch (Exception ex)
        {
            if (request != _jsonLoad) return;
            DiagnosticLog.Default.Write("OfflineAnalysis.LoadJson", ex);
            Plans = [];
            _selectedPlan = null;
            SetStatus("A JSON-fájl nem olvasható vagy nem érvényes PostgreSQL EXPLAIN-formátumú. Válassz másik fájlt.");
        }
        finally
        {
            if (request == _jsonLoad) { _isLoadingJson = false; NotifySources(); }
        }
    }
    /// <summary>A teljes SQL-fájlból utasításlistát készít; a kiválasztott tervvel való párosítást a felhasználó erősíti meg.</summary>
    public async Task LoadSqlAsync(string path)
    {
        int request = ++_sqlLoad;
        _isLoadingSql = true;
        Invalidate();
        _sqlText = "";
        Statements = [];
        _selectedStatement = null;
        SqlFileName = Path.GetFileName(path);
        NotifySources();
        SetStatus("SQL-fájl betöltése…");
        try
        {
            string sql = await _reader.ReadAsync(path);
            if (request != _sqlLoad) return;
            var parsed = _workflow.ParseSql(sql);
            if (!parsed.IsSuccess || parsed.Statements.Count == 0) throw new FormatException(parsed.ErrorMessage ?? "A fájl nem tartalmaz SQL-utasítást.");
            _sqlText = sql;
            Statements = parsed.Statements;
            _selectedStatement = Statements.Count == 1 ? Statements[0] : null;
            SetStatus("Az SQL betöltve. Válassz utasítást és tervet, majd erősítsd meg, hogy összetartoznak.");
        }
        catch (Exception ex)
        {
            if (request != _sqlLoad) return;
            DiagnosticLog.Default.Write("OfflineAnalysis.LoadSql", ex);
            _sqlText = "";
            Statements = [];
            _selectedStatement = null;
            SqlFileName = "Nincs érvényes SQL-fájl.";
            SetStatus("Az SQL-fájl nem olvasható vagy nem dolgozható fel. A JSON-terv önállóan továbbra is elemezhető.");
        }
        finally
        {
            if (request == _sqlLoad) { _isLoadingSql = false; NotifySources(); }
        }
    }
    /// <summary>Csak az SQL-bemenetet távolítja el, így a már betöltött terv önállóan tovább elemezhető.</summary>
    public void ClearSql()
    {
        ++_sqlLoad;
        _isLoadingSql = false;
        Invalidate();
        _sqlText = "";
        Statements = [];
        _selectedStatement = null;
        SqlFileName = "Nincs SQL-fájl; önálló tervelemzés készül.";
        NotifySources();
        SetStatus("Önálló tervelemzés: SQL-hez kötött megállapítások nem készülnek.");
    }
    public void Cancel() => _cancellation?.Cancel();
    /// <summary>Mindkét fájlbemenetet és a párosítást törli; korábbi betöltések már nem publikálhatnak.</summary>
    public void Reset()
    {
        _jsonLoad++; _sqlLoad++;
        _isLoadingJson = _isLoadingSql = false;
        Invalidate();
        Plans = []; Statements = []; _selectedPlan = null; _selectedStatement = null; _sqlText = "";
        JsonFileName = "Nincs betöltött JSON-fájl.";
        SqlFileName = "Nincs SQL-fájl; önálló tervelemzés készül.";
        NotifySources();
        SetStatus("Tölts be EXPLAIN JSON-t. SQL-fájlt akkor adj meg, ha a tervvel együtt szeretnéd elemezni.");
    }
    /// <summary>A megerősített terv/SQL páron futtat helyi elemzést, majd az eredményt a fő nézetnek adja át.</summary>
    public async Task AnalyzeAsync()
    {
        if (!CanAnalyze) return;
        var plan = SelectedPlan!;
        var statement = SelectedStatement;
        string sql = _sqlText;
        bool hasSql = HasSql;
        int revision = _revision;
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        var token = cancellation.Token;
        IsBusy = true;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanAnalyze));
        SetStatus("Offline elemzés folyamatban…");
        bool Current() => revision == _revision && ReferenceEquals(cancellation, _cancellation);
        try
        {
            var (result, suggestions, status) = await AnalyzeSelectionAsync(plan, hasSql ? statement : null, sql, token);
            result.IsOffline = true;
            token.ThrowIfCancellationRequested();
            if (!Current()) return;
            SetStatus(status + " Adatbázis-művelet nem történt.");
            _show(result, suggestions);
            if (RecordAnalysis is not null)
            {
                // Megőrizzük a teljes dokumentumot, mert az utasítások sorszáma és forráspozíciója erre vonatkozik.
                try { await RecordAnalysis(result, hasSql ? sql : ""); }
                catch (Exception ex)
                {
                    DiagnosticLog.Default.Write("OfflineAnalysis.Record", ex);
                    if (Current()) SetStatus("Az offline elemzés elkészült, de az előzménymentés nem sikerült.");
                }
            }
        }
        catch (OperationCanceledException) { if (Current()) SetStatus("Az offline elemzés megszakítva."); }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Write("OfflineAnalysis.Analyze", ex);
            if (Current()) SetStatus("Az offline elemzés nem sikerült. Ellenőrizd a kiválasztott fájlokat és párosítást.");
        }
        finally
        {
            if (ReferenceEquals(cancellation, _cancellation)) _cancellation = null;
            IsBusy = false;
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(CanAnalyze));
        }
    }
    /// <summary>SQL nélkül csak a tervszabályokat futtatja; SQL-lel az utasítás- és összekapcsolt megfigyeléseket is elkészíti.</summary>
    private async Task<(CombinedAnalysisResult Result, IReadOnlyList<SqlRewriteSuggestion> Suggestions, string Status)> AnalyzeSelectionAsync(
        ExecutionPlan plan, SqlStatementSummary? statement, string sql, CancellationToken token)
    {
        var findings = await _workflow.AnalyzePlansAsync([plan], token);
        token.ThrowIfCancellationRequested();
        var planFindings = findings.Where(f => f.PlanIndex == plan.PlanIndex);
        if (statement is null)
        {
            var planOnly = new CombinedAnalysisResult(new(new SqlStatementSummary { StatementIndex = 0, StatementType = "Nincs SQL" }, plan), [], planFindings);
            return (planOnly, [], "Az önálló tervelemzés elkészült.");
        }

        var analysis = await _workflow.AnalyzeSqlAsync(sql, token);
        token.ThrowIfCancellationRequested();
        if (!analysis.Summary.IsSuccess) throw new FormatException(analysis.Summary.ErrorMessage);
        var selected = analysis.Summary.Statements.Single(s => s.StatementIndex == statement.StatementIndex);
        var result = _workflow.Combine(new(selected, plan), analysis.Findings.Where(f => f.StatementIndex == selected.StatementIndex), planFindings);
        var (suggestions, status) = await SuggestSqlAsync(sql, selected, token);
        return (result, suggestions, "Az offline SQL- és tervelemzés elkészült." + status);
    }

    /// <summary>A közös átírómotort adatbázis-metaadat nélkül futtatja; az eredmény ellenőrizetlen offline javaslat.</summary>
    private async Task<(IReadOnlyList<SqlRewriteSuggestion> Suggestions, string Status)> SuggestSqlAsync(
        string sql, SqlStatementSummary statement, CancellationToken token)
    {
        if (statement.StatementType != "SELECT") return ([], " SQL-átírás csak SELECT utasításhoz érhető el.");
        try
        {
            // Ugyanaz a motor, mint az online javaslatoknál, de katalógusadatok és adatbázis-kapcsolat nélkül.
            var suggestions = await Task.Run(() => _rewriteService.SuggestCombinedStatement(sql, statement, token), token);
            string status = suggestions.Count > 0
                ? $" {suggestions.Count} SQL-javaslat készült; az eredményegyezés és a gyorsulás nincs ellenőrizve."
                : " A rendelkezésre álló adatok alapján nem készült SQL-átírási javaslat.";
            return (suggestions, status);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DiagnosticLog.Default.Write("OfflineAnalysis.Rewrite", ex);
            return ([], " Az SQL-javaslatok előállítása nem sikerült.");
        }
    }

    /// <summary>Bemenetváltozáskor visszavonja a párosítást és a korábbi eredményt, valamint megszakítja az aktív elemzést.</summary>
    private void Invalidate()
    {
        _revision++;
        Cancel();
        _pairConfirmed = false;
        _clear();
        OnPropertyChanged(nameof(PairConfirmed));
        OnPropertyChanged(nameof(CanAnalyze));
    }
    private void SetStatus(string text) { Status = text; OnPropertyChanged(nameof(Status)); }
    /// <summary>Együtt frissíti a fájlnevek, kiválasztott bemenetek és elemzési gomb kötéseit.</summary>
    private void NotifySources()
    {
        foreach (string name in new[] { nameof(Plans), nameof(Statements), nameof(SelectedPlan), nameof(SelectedStatement), nameof(JsonFileName), nameof(SqlFileName), nameof(SqlPreview), nameof(HasSql), nameof(SourceDescription), nameof(PlanModeDescription), nameof(IsLoading), nameof(CanAnalyze) }) OnPropertyChanged(name);
    }
    /// <summary>A parser által megadott karaktertartományból kivágja a kiválasztott utasítás előnézetét.</summary>
    private static string StatementText(string sql, SqlStatementSummary statement)
    {
        int start = statement.TextStart ?? 0;
        int length = statement.TextLength;
        return start >= 0 && start <= sql.Length && length > 0 && length <= sql.Length - start ? sql.Substring(start, length) : sql;
    }
    /// <summary>A mért sor/idő mezők vagy a becsült költségek jelenlétéből állapítja meg a terv módját.</summary>
    private static PlanCaptureMode DetectMode(ExecutionPlan plan)
    {

        var nodes = plan.Root.DescendantsAndSelf().ToArray();
        return plan.ExecutionTime is not null || nodes.Any(n => n.ActualRows is not null || n.ActualLoops is not null || n.ActualTotalTime is not null) ? PlanCaptureMode.Actual
            : nodes.Any(n => n.PlanRows is not null || n.TotalCost is not null || n.StartupCost is not null) ? PlanCaptureMode.Estimated : PlanCaptureMode.Unknown;
    }
}
