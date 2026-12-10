namespace SqlPlanVisualizer.Desktop.Services;
// A natív fájlablakok nem részei a hordozható ViewModel-teszteknek; WPF-tesztjeik a Desktop.Tests projektben maradnak.
public class FileDialogService
{
    public string? SelectSqlFile() => null;
    public string? SelectJsonFile() => null;
    public string? SelectSqlSavePath(string defaultFileName) => null;
}
