using System.IO;
using System.Text;
using System.Windows.Input;
using SqlPlanVisualizer.Desktop.Commands;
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
    public string SqlSaveStatus { get => _sqlSaveStatus; private set { _sqlSaveStatus = value; OnPropertyChanged(); } }

    private void InitializeSqlExport(Func<string, string?>? selectSqlSavePath)
    {
        _selectSqlSavePath = selectSqlSavePath ?? new FileDialogService().SelectSqlSavePath;
        SaveSqlCommand = new AsyncRelayCommand(SaveSqlFromDialogAsync);
    }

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

    public async Task<bool> SaveSqlAsync(string? path, CancellationToken cancellationToken = default)
    {
        if (!CanSaveSql) return false;
        if (string.IsNullOrWhiteSpace(path)) { SqlSaveStatus = "A mentés megszakítva."; return false; }
        _isSavingSql = true;
        SqlSaveStatus = "Az SQL mentése…";
        OnPropertyChanged(nameof(CanSaveSql));
        string? temporary = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            string target = Path.GetFullPath(path);
            string sql = SqlDisplayFormatter.Format(Suggestion.SuggestedSql);
            temporary = Path.Combine(Path.GetDirectoryName(target)!, "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            await File.WriteAllTextAsync(temporary, sql, new UTF8Encoding(false), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target, true);
            temporary = null;
            SqlSaveStatus = $"SQL mentve: {Path.GetFileName(target)}";
            return true;
        }
        catch (OperationCanceledException) { SqlSaveStatus = "A mentés megszakadt."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { SqlSaveStatus = "Nem sikerült menteni az SQL-t. Válassz másik fájlt vagy mappát."; }
        finally
        {
            if (temporary is not null)
                try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _isSavingSql = false;
            OnPropertyChanged(nameof(CanSaveSql));
        }
        return false;
    }
}
