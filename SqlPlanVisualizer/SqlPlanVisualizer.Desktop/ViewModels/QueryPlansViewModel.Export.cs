using System.IO;
using System.Text;
using System.Text.Json;

namespace SqlPlanVisualizer.Desktop.ViewModels;

/// <summary>A mentéshez kiválasztott, változatlan PostgreSQL JSON és a hozzá tartozó nézetverzió.</summary>
public sealed record PlanJsonExport(string Json, string DefaultFileName, long Revision);

public sealed partial class QueryPlansViewModel
{
    private long _exportRevision;
    private bool _isExporting;
    private string _exportStatus = "";
    public bool CanExportSuggestedJson => !_isExporting && !string.IsNullOrWhiteSpace(Comparison?.Execution?.SuggestedPlanJson);
    public bool CanExportOriginalJson => !_isExporting && !string.IsNullOrWhiteSpace(Comparison?.Execution?.OriginalPlanJson);
    public string ExportStatus { get => _exportStatus; private set { _exportStatus = value; OnPropertyChanged(); } }
    public string ExportHint => Comparison?.Execution is { } report &&
        (!string.IsNullOrWhiteSpace(report.SuggestedPlanJson) || !string.IsNullOrWhiteSpace(report.OriginalPlanJson))
        ? "A már elkészült terv mentése. A lekérdezés nem fut le újra."
        : "Ehhez az összehasonlításhoz nincs elmentett JSON-forrás.";

    public PlanJsonExport? PrepareJsonExport(bool suggested)
    {
        if (suggested ? !CanExportSuggestedJson : !CanExportOriginalJson) return null;
        string json = suggested ? Comparison!.Execution!.SuggestedPlanJson : Comparison!.Execution!.OriginalPlanJson;
        return new(json, suggested ? "javasolt-terv.json" : "eredeti-terv.json", _exportRevision);
    }

    public async Task<bool> SaveJsonAsync(PlanJsonExport export, string? path, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(path) || _isExporting) return false;
        if (export.Revision != _exportRevision)
        {
            ExportStatus = "A megjelenített terv közben megváltozott. Indítsd újra a mentést.";
            return false;
        }
        _isExporting = true;
        NotifyJsonExport();
        string? temporary = null;
        bool IsCurrent() => export.Revision == _exportRevision;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(export.Json);
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() == 0 ||
                document.RootElement.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("Plan", out var plan) || plan.ValueKind != JsonValueKind.Object))
                throw new JsonException();
            string target = Path.GetFullPath(path);
            temporary = Path.Combine(Path.GetDirectoryName(target)!, "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            await File.WriteAllTextAsync(temporary, export.Json, new UTF8Encoding(false), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target, true);
            temporary = null;
            if (IsCurrent()) ExportStatus = $"Terv mentve: {Path.GetFileName(target)}";
            return true;
        }
        catch (OperationCanceledException) { if (IsCurrent()) ExportStatus = "A mentés megszakadt."; }
        catch (JsonException) { if (IsCurrent()) ExportStatus = "A terv JSON-forrása nem olvasható, ezért nem mentettük el."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { if (IsCurrent()) ExportStatus = "Nem sikerült menteni a tervet. Válassz másik fájlt vagy mappát."; }
        finally
        {
            if (temporary is not null)
                try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            _isExporting = false;
            NotifyJsonExport();
        }
        return false;
    }

    private void ResetJsonExport() { _exportRevision++; ExportStatus = ""; }
    private void NotifyJsonExport()
    {
        OnPropertyChanged(nameof(CanExportSuggestedJson));
        OnPropertyChanged(nameof(CanExportOriginalJson));
        OnPropertyChanged(nameof(ExportHint));
    }
}
