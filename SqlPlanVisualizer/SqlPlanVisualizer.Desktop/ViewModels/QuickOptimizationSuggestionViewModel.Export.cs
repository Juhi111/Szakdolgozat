using System.IO;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using SqlPlanVisualizer.Desktop.Services;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public sealed partial class QuickOptimizationSuggestionViewModel
{
    private bool _isSavingSql;
    private string _sqlSaveStatus = "";
    private Func<string, string?> _selectSqlSavePath = null!;
    public ICommand SaveSqlCommand { get; private set; } = null!;
    public bool CanSaveSql => !_isSavingSql && !string.IsNullOrWhiteSpace(Suggestion.SuggestedSql);
    public string SqlSaveStatus { get => _sqlSaveStatus; private set { SetProperty(ref _sqlSaveStatus, value); } }

    /// <summary>A kártya mentési parancsát a megadott vagy alapértelmezett fájlválasztóhoz köti.</summary>
    private void InitializeSqlExport(Func<string, string?>? selectSqlSavePath)
    {
        _selectSqlSavePath = selectSqlSavePath ?? new FileDialogService().SelectSqlSavePath;
        SaveSqlCommand = new AsyncRelayCommand(SaveSqlFromDialogAsync);
    }

    /// <summary>A változat típusához illő fájlnevet ajánl, majd elindítja a kiválasztott cél mentését.</summary>
    private async Task SaveSqlFromDialogAsync()
    {
        if (!CanSaveSql) return;
        try
        {
            string name = Suggestion.IsExperimental ? "opcionalis-sql.sql" : "javasolt-sql.sql";
            await SaveSqlAsync(_selectSqlSavePath(name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        { SqlSaveStatus = "Nem sikerült megnyitni a mentési ablakot. Próbáld újra."; }
    }

    /// <summary>Megjelenítési formázás után atomikusan menti a javasolt SQL-t; a javaslat eredeti szövegét nem módosítja.</summary>
    public async Task<bool> SaveSqlAsync(string? path, CancellationToken cancellationToken = default)
    {
        if (!CanSaveSql) return false;
        if (string.IsNullOrWhiteSpace(path)) { SqlSaveStatus = "A mentés megszakítva."; return false; }
        _isSavingSql = true;
        SqlSaveStatus = "Az SQL mentése…";
        OnPropertyChanged(nameof(CanSaveSql));
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string target = Path.GetFullPath(path);
            string sql = SqlDisplayFormatter.Format(Suggestion.SuggestedSql);
            await AtomicFileWriter.WriteTextAsync(target, sql, overwrite: true, cancellationToken);
            SqlSaveStatus = $"SQL mentve: {Path.GetFileName(target)}";
            return true;
        }
        catch (OperationCanceledException) { SqlSaveStatus = "A mentés megszakadt."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { SqlSaveStatus = "Nem sikerült menteni az SQL-t. Válassz másik fájlt vagy mappát."; }
        finally
        {
            _isSavingSql = false;
            OnPropertyChanged(nameof(CanSaveSql));
        }
        return false;
    }
}
