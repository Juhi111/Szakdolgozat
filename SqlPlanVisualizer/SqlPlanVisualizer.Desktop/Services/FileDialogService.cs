namespace SqlPlanVisualizer.Desktop.Services;

/// <summary>
/// Fájlkezelési párbeszédablakokat biztosít SQL- és JSON-fájlok megnyitásához, valamint SQL-fájlok mentéséhez.
/// </summary>
public class FileDialogService
{
    /// <summary>Mentési célfájlt kér; a megszakított párbeszédablak null értéket ad vissza.</summary>
    public string? SelectSqlSavePath(string defaultFileName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Javasolt SQL mentése",
            Filter = "SQL-fájlok (*.sql)|*.sql",
            FileName = defaultFileName,
            DefaultExt = ".sql",
            AddExtension = true,
            CheckPathExists = true,
            OverwritePrompt = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? SelectSqlFile() => SelectFile("SQL-fájl kiválasztása", "SQL-fájlok (*.sql)|*.sql");

    public string? SelectJsonFile() => SelectFile("EXPLAIN JSON-fájl kiválasztása", "JSON-fájlok (*.json)|*.json");

    /// <summary>Egy létező SQL- vagy JSON-fájl útvonalát kéri be, a tartalmat még nem olvassa.</summary>
    private static string? SelectFile(string title, string filter)
    {
        var fileBrowser = new Microsoft.Win32.OpenFileDialog
        {
            Title = title,
            Filter = filter,
            Multiselect = false,
            CheckFileExists = true
        };

        return fileBrowser.ShowDialog() == true ? fileBrowser.FileName : null;
    }
}
