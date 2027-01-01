using System.Text.Json;
using System.Text.Json.Serialization;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.History;

namespace SqlPlanVisualizer.Infrastructure.FileSystem;

/// <summary>Az elemzési előzmények mentése, betöltése és törlése.</summary>
public class AnalysisHistoryService
{
    private const int SupportedFormatVersion = 1;
    private const int MaximumSuggestionDepth = 32;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Verziózott előzményt ír új, időbélyeges fájlba; az atomi írás miatt félkész JSON nem marad a célhelyen.</summary>
    public async Task<string> SaveAsync(AnalysisHistoryEntry entry, string directory)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ValidateDirectory(directory);

        Directory.CreateDirectory(directory);

        string timestamp = entry.CreatedAt.UtcDateTime.ToString("yyyyMMdd_HHmmss_fff");

        string fileName = $"{timestamp}_{entry.Id:N}.json";
        string destination = Path.Combine(directory, fileName);

        await AtomicFileWriter.WriteAsync(destination,
            (stream, token) => JsonSerializer.SerializeAsync(stream, entry, JsonOptions, token), overwrite: false);
        return destination;
    }

    /// <summary>Visszaolvassa és szerkezetileg ellenőrzi az előzményt, mielőtt a felület modellként használná.</summary>
    public async Task<AnalysisHistoryEntry> LoadAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string json = await File.ReadAllTextAsync(path);
        var entry = JsonSerializer.Deserialize<AnalysisHistoryEntry>(json, JsonOptions)
            ?? throw new JsonException("Az előzmény nem tartalmaz bejegyzést.");
        ValidateEntry(entry);
        return entry;
    }

    /// <summary>A külső JSON kötelező adatait, tervét és összehasonlítását ellenőrzi; rekurzív összehasonlítást nem enged.</summary>
    private static void ValidateEntry(AnalysisHistoryEntry entry, bool allowComparison = true)
    {
        if (entry.FormatVersion != SupportedFormatVersion)
            throw new JsonException($"Nem támogatott előzményformátum: {entry.FormatVersion}.");
        if (entry.Id == Guid.Empty || entry.CreatedAt == default || entry.PlanIndex < 1 ||
            entry.SqlFindings is null || entry.PlanFindings is null || entry.CombinedFindings is null ||
            entry.SqlFindings.Any(f => f is null) || entry.PlanFindings.Any(f => f is null) || entry.CombinedFindings.Any(f => f is null))
            throw new JsonException("Az előzmény hiányos vagy hibás adatokat tartalmaz.");

        if (entry.IsPlanOnly)
        {
            if (entry.IsSqlOnly || entry.StatementIndex != 0 || !string.IsNullOrWhiteSpace(entry.SqlText) ||
                entry.SqlFindings.Count != 0 || entry.CombinedFindings.Count != 0 || entry.Comparison is not null)
                throw new JsonException("A csak tervet tartalmazó előzmény hibás.");
        }
        else if (entry.StatementIndex < 1)
            throw new JsonException("Érvénytelen utasítássorszám az előzményben.");

        if (entry.Plan is { } plan) ValidatePlan(plan.Root);
        if (entry.Comparison is not { } comparison) return;

        if (!allowComparison || entry.IsSqlOnly || comparison.Suggested is null || comparison.Suggestion is null ||
            comparison.Samples is null || comparison.Steps is null || comparison.Steps.Any(s => s is null) ||
            comparison.ResultCheck is null && comparison.Samples.Count != 0)
            throw new JsonException("Hiányos összehasonlítás az előzményben.");

        ValidateSuggestion(comparison.Suggestion);
        ValidateEntry(comparison.Suggested, allowComparison: false);
        if (comparison.MeasuredOriginal is { } measured) ValidateEntry(measured, allowComparison: false);
        if (comparison.ResultCheck is not null) ValidateSamples(comparison.Samples);
        foreach (var step in comparison.Steps)
        {
            if (step.ResultCheck is null || step.Index < 1 || step.Title is null || step.CapturedAt == default)
                throw new JsonException("Hiányos lépésmérés az előzményben.");
            ValidateSamples(step.Samples);
        }
    }

    /// <summary>A mentett átírási láncot mélységkorláttal ellenőrzi, így hibás vagy önmagába ágyazott adat nem járható be korlátlanul.</summary>
    private static void ValidateSuggestion(SqlRewriteSuggestion? suggestion, int depth = 0)
    {
        if (suggestion is null || depth > MaximumSuggestionDepth || suggestion.RuleId is null || suggestion.Title is null || suggestion.OriginalSql is null ||
            suggestion.SuggestedSql is null || suggestion.Explanation is null || suggestion.Preconditions is null ||
            suggestion.AppliedSteps is null || suggestion.ExperimentalChoices is null || suggestion.RemainingFindings?.Any(f => f is null) == true)
            throw new JsonException("Hiányos SQL-javaslat az előzményben.");
        foreach (var step in suggestion.AppliedSteps) ValidateSuggestion(step, depth + 1);
        if (suggestion.ExperimentalBase is { } baseline) ValidateSuggestion(baseline, depth + 1);
    }

    /// <summary>A mérési körök sorszámát és véges, nem negatív időadatait ellenőrzi a benchmark visszaállítása előtt.</summary>
    private static void ValidateSamples(IReadOnlyList<BenchmarkSample>? samples)
    {
        if (samples is null || samples.Count < RewriteMeasurementPolicy.ShortPairs || samples.Any(s => s is null || s.Round < 1 ||
            !double.IsFinite(s.OriginalMilliseconds) || !double.IsFinite(s.SuggestedMilliseconds) || s.OriginalMilliseconds < 0 || s.SuggestedMilliseconds < 0))
            throw new JsonException("Érvénytelen mérési minták az előzményben.");
    }

    /// <summary>A mentett tervfa minden csomópontjának minimális szerkezetét ellenőrzi.</summary>
    private static void ValidatePlan(HistoryPlanNode? node)
    {
        if (node is null || string.IsNullOrWhiteSpace(node.NodeType) || node.Children is null ||
            node.AdditionalProperties is null || node.FilterExpressionSignatures is null)
            throw new JsonException("Hiányos mentett végrehajtási terv.");
        foreach (var child in node.Children) ValidatePlan(child);
    }

    /// <summary>Az előzményfájlokat külön tölti be; sérült fájl mellett a többi találat használható marad.</summary>
    public async Task<(
        List<LoadedHistoryEntry> Entries,
        List<string> Errors)> LoadAllAsync(string directory)
    {
        var entries = new List<LoadedHistoryEntry>();
        var errors = new List<string>();

        foreach (string path in GetHistoryPaths(directory))
        {
            try
            {
                entries.Add(new LoadedHistoryEntry(Path.GetFullPath(path), await LoadAsync(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        return (
            entries.OrderByDescending(item => item.Entry.CreatedAt).ToList(),
            errors);
    }

    /// <summary>Törlés előtt újraolvassa az azonosítót, hogy ne töröljön egy időközben lecserélt fájlt.</summary>
    public async Task<bool> DeleteAsync(LoadedHistoryEntry item)
    {
        ArgumentNullException.ThrowIfNull(item);

        AnalysisHistoryEntry current;
        try
        {
            current = await LoadAsync(item.FilePath);
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }

        if (current.Id != item.Entry.Id)
            throw new IOException("Az előzményfájl tartalma megváltozott. Frissítsd a listát törlés előtt.");

        File.Delete(item.FilePath);
        return true;
    }

    /// <summary>A kijelölt mappa közvetlen JSON-fájljait listázza; nem létező mappa üres előzménylista.</summary>
    private static string[] GetHistoryPaths(string directory)
    {
        ValidateDirectory(directory);

        try
        {
            return Directory.GetFiles(directory, "*.json");
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    /// <summary>A fájlművelet előtt teljes elérési utat követel meg az előzménymappához.</summary>
    private static void ValidateDirectory(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        if (!Path.IsPathFullyQualified(directory))
        {
            throw new ArgumentException(
                "Teljes mappaútvonal szükséges.",
                nameof(directory));
        }
    }
}
