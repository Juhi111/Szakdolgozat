using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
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
    private string _statusMessage = string.Empty;
    private readonly IAnalysisWorkflowService _workflow;
    private SqlDocumentAnalysis? _sqlAnalysis;
    private int _sqlVersion;
    public IReadOnlyList<SqlRewriteSuggestion> RewriteSuggestions
    {
        get => _rewriteSuggestions;
        private set
        {
            _rewriteSuggestions = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasRewriteSuggestions));
        }
    }

    public bool HasRewriteSuggestions => RewriteSuggestions.Count > 0;


    public QuickOptimizationViewModel(FileDialogService fileDialogService, ITextFileReader textFileReader, DatabaseSession databaseSession, IAnalysisWorkflowService workflow, SqlRewriteService rewriteService)
    {
        _fileDialogService = fileDialogService;
        _textFileReader = textFileReader;
        _databaseSession = databaseSession;
        _workflow = workflow;
        _rewriteService = rewriteService;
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

            _sqlText = value;
            _sqlVersion++;
            _sqlAnalysis = null;
            _rewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();
            RewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();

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
        OnPropertyChanged(nameof(ConnectionSummary));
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
        RewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();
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

        _sqlAnalysis = null;
        _rewriteSuggestions = Array.Empty<SqlRewriteSuggestion>();

        StatusMessage = "Az SQL feldolgozása és a szabályok ellenőrzése…";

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

            _sqlAnalysis = analysis;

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

            _rewriteSuggestions = suggestions;
            StatusMessage = suggestions.Count == 0
                ? "Az elemzés elkészült. A jelenlegi szabályok és rendelkezésre álló adatok alapján nem készült átírási javaslat."
                : $"Az elemzés elkészült. {analysis.Findings.Count} megfigyelés és {suggestions.Count} SQL-változat készült. Eredményellenőrzés és mérés még nem történt.";
        }
        catch (Exception ex)
        {
            SqlPlanVisualizer.Infrastructure.Diagnostics.DiagnosticLog.Default
                .Write("QuickOptimization.SqlAnalysis", ex);

            StatusMessage = version == _sqlVersion
                ? "Az SQL elemzése nem sikerült. A részleteket a napló tartalmazza."
                : "Az SQL közben megváltozott. Indítsd újra az elemzést.";
        }
    }
}
