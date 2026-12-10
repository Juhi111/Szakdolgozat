namespace SqlPlanVisualizer.Desktop.Services;

/// <summary>Az SQL- és JSON-bemenetek fájlválasztása, felületi munkamenettől függetlenül.</summary>
public interface IInputFileDialogService
{
    string? SelectSqlFile();
    string? SelectJsonFile();
}
