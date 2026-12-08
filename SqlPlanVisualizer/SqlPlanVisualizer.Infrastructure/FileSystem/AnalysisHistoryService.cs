using System.Text.Json;
using System.Text.Json.Serialization;
using SqlPlanVisualizer.Core.Models.History;

namespace SqlPlanVisualizer.Infrastructure.FileSystem
{
    /// <summary>
    /// Az elemzési előzmények mentését, betöltését és törlését kezeli.
    /// </summary>
    public class AnalysisHistoryService
    {
        private static readonly JsonSerializerOptions jsonOptions = new()
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>
        /// Külön JSON-fájlba menti a bejegyzést,
        /// és visszaadja a fájl elérési útját.
        /// </summary>
        public async Task<string> SaveAsync(
            AnalysisHistoryEntry entry,
            string directory)
        {
            ArgumentNullException.ThrowIfNull(entry);
            ValidateDirectory(directory);

            Directory.CreateDirectory(directory);

            string timestamp =
                entry.CreatedAt.UtcDateTime.ToString("yyyyMMdd_HHmmss_fff");

            string fileName = $"{timestamp}_{entry.Id:N}.json";
            string destination = Path.Combine(directory, fileName);

            string temporaryPath = Path.Combine(
                directory,
                $"{Guid.NewGuid():N}.tmp");

            try
            {
                using (var stream = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(
                        stream,
                        entry,
                        jsonOptions);
                }

                File.Move(temporaryPath, destination);

                return destination;
            }
            finally
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>
        /// Egy mentett elemzési bejegyzést olvas vissza,
        /// és ellenőrzi a kötelező adatait.
        /// </summary>
        public async Task<AnalysisHistoryEntry> LoadAsync(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            string json = await File.ReadAllTextAsync(path);

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            // A hiányzó mezőket még deszerializálás előtt ellenőrizzük.
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("FormatVersion", out var version) ||
                version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out int formatVersion) ||
                !root.TryGetProperty("Id", out _) ||
                !root.TryGetProperty("CreatedAt", out _) ||
                !HasArray(root, "SqlFindings") ||
                !HasArray(root, "PlanFindings") ||
                !HasArray(root, "CombinedFindings"))
            {
                throw new JsonException(
                    "A fájl nem érvényes elemzési előzmény.");
            }

            if (formatVersion != 1)
            {
                throw new JsonException(
                    $"Nem támogatott előzményformátum: {formatVersion}.");
            }

            var entry = JsonSerializer.Deserialize<AnalysisHistoryEntry>(
                json,
                jsonOptions)
                ?? throw new JsonException(
                    "Az előzmény nem tartalmaz bejegyzést.");

            ValidateEntry(entry);
            ValidateNestedShape(root);

            return entry;
        }

        private static void ValidateEntry(AnalysisHistoryEntry entry, int depth = 0)
        {
            if (depth > 2 || entry.FormatVersion != 1 || entry.Id == Guid.Empty || entry.CreatedAt == default || entry.PlanIndex < 1 ||
                entry.SqlFindings is null || entry.PlanFindings is null || entry.CombinedFindings is null ||
                entry.SqlFindings.Any(f => f is null) || entry.PlanFindings.Any(f => f is null) || entry.CombinedFindings.Any(f => f is null) ||
                entry.IsSqlOnly && entry.IsPlanOnly ||
                (entry.IsPlanOnly ? entry.StatementIndex != 0 || !string.IsNullOrWhiteSpace(entry.SqlText) || entry.SqlFindings.Count != 0 || entry.CombinedFindings.Count != 0 || entry.Comparison is not null : entry.StatementIndex < 1))
                throw new JsonException("Az előzmény hiányos vagy hibás adatokat tartalmaz.");
            if (entry.Plan is { } plan) ValidatePlan(plan.Root);
            if (entry.Comparison is not { } comparison) return;
            if (depth != 0 || entry.IsSqlOnly || comparison.Suggested is null || comparison.Suggestion is null ||
                comparison.Samples is null || comparison.Steps is null || comparison.Steps.Any(s => s is null) ||
                comparison.ResultCheck is null && comparison.Samples.Count != 0)
                throw new JsonException("Hiányos összehasonlítás az előzményben.");
            ValidateSuggestion(comparison.Suggestion);
            ValidateEntry(comparison.Suggested, depth + 1);
            if (comparison.MeasuredOriginal is { } measured) ValidateEntry(measured, depth + 1);
            if (comparison.ResultCheck is not null) ValidateSamples(comparison.Samples);
            foreach (var step in comparison.Steps)
            {
                if (step.ResultCheck is null || step.Index < 1 || step.Title is null || step.CapturedAt == default)
                    throw new JsonException("Hiányos lépésmérés az előzményben.");
                ValidateSamples(step.Samples);
            }
        }

        private static void ValidateSuggestion(SqlPlanVisualizer.Core.Models.SqlRewriteSuggestion? suggestion, int depth = 0)
        {
            if (suggestion is null || depth > 32 || suggestion.RuleId is null || suggestion.Title is null || suggestion.OriginalSql is null ||
                suggestion.SuggestedSql is null || suggestion.Explanation is null || suggestion.Preconditions is null ||
                suggestion.AppliedSteps is null || suggestion.ExperimentalChoices is null || suggestion.RemainingFindings?.Any(f => f is null) == true)
                throw new JsonException("Hiányos SQL-javaslat az előzményben.");
            foreach (var step in suggestion.AppliedSteps) ValidateSuggestion(step, depth + 1);
            if (suggestion.ExperimentalBase is { } baseline) ValidateSuggestion(baseline, depth + 1);
        }

        private static void ValidateSamples(IReadOnlyList<SqlPlanVisualizer.Core.Models.BenchmarkSample>? samples)
        {
            if (samples is null || samples.Count < 3 || samples.Any(s => s is null || s.Round < 1 ||
                !double.IsFinite(s.OriginalMilliseconds) || !double.IsFinite(s.SuggestedMilliseconds) || s.OriginalMilliseconds < 0 || s.SuggestedMilliseconds < 0))
                throw new JsonException("Érvénytelen mérési minták az előzményben.");
        }

        private static void ValidatePlan(HistoryPlanNode? node)
        {
            if (node is null || string.IsNullOrWhiteSpace(node.NodeType) || node.Children is null ||
                node.AdditionalProperties is null || node.FilterExpressionSignatures is null)
                throw new JsonException("Hiányos mentett végrehajtási terv.");
            foreach (var child in node.Children) ValidatePlan(child);
        }

        private static void ValidateNestedShape(JsonElement entry)
        {
            if (!entry.TryGetProperty("Comparison", out var comparison) || comparison.ValueKind == JsonValueKind.Null) return;
            if (comparison.ValueKind != JsonValueKind.Object || !comparison.TryGetProperty("Suggested", out var suggested) ||
                !comparison.TryGetProperty("Suggestion", out var suggestion) || suggestion.ValueKind != JsonValueKind.Object ||
                !HasArray(comparison, "Samples") || !HasArray(comparison, "Steps"))
                throw new JsonException("Hiányos összehasonlítás az előzményben.");
            Check(suggested);
            if (comparison.TryGetProperty("MeasuredOriginal", out var measured) && measured.ValueKind != JsonValueKind.Null) Check(measured);
            static void Check(JsonElement nested)
            {
                if (nested.ValueKind != JsonValueKind.Object || !nested.TryGetProperty("Id", out _) || !nested.TryGetProperty("CreatedAt", out _) ||
                    !nested.TryGetProperty("FormatVersion", out _) || !HasArray(nested, "SqlFindings") || !HasArray(nested, "PlanFindings") || !HasArray(nested, "CombinedFindings"))
                    throw new JsonException("Hiányos elemzés az összehasonlításban.");
            }
        }

        /// <summary>
        /// Betölti a mappa előzményeit, a legújabbal kezdve.
        /// A hibás fájlokról külön hibalistát ad vissza.
        /// </summary>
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
                catch (Exception ex) when (
                    ex is IOException or
                    UnauthorizedAccessException or
                    JsonException)
                {
                    errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
                }
            }

            return (
                entries.OrderByDescending(item => item.Entry.CreatedAt).ToList(),
                errors);
        }

        /// <summary>
        /// Közvetlenül a kiválasztott fájlt törli, az azonosító ellenőrzése után.
        /// Más előzményfájlokat nem olvas be. Hiányzó fájl esetén false értéket ad.
        /// </summary>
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

        /// <summary>
        /// Törli a mappában található érvényes előzményfájlokat.
        /// Visszaadja a törlések számát és a feldolgozási hibákat.
        /// Egy fájl hibája nem szakítja meg a többi törlését.
        /// </summary>
        public async Task<(
            int DeletedCount,
            List<string> Errors)> DeleteAllAsync(string directory)
        {
            int deletedCount = 0;
            var errors = new List<string>();

            foreach (string path in GetHistoryPaths(directory))
            {
                try
                {
                    // Csak ellenőrzött előzményfájlt törlünk.
                    await LoadAsync(path);

                    File.Delete(path);
                    deletedCount++;
                }
                catch (Exception ex) when (
                    ex is IOException or
                    UnauthorizedAccessException or
                    JsonException)
                {
                    errors.Add(
                        $"{Path.GetFileName(path)}: {ex.Message}");
                }
            }

            return (deletedCount, errors);
        }

        /// <summary>
        /// Visszaadja a mappa közvetlen JSON-fájljait.
        /// Nem létező mappa esetén üres tömböt ad vissza.
        /// </summary>
        private static string[] GetHistoryPaths(string directory)
        {
            ValidateDirectory(directory);

            try
            {
                return Directory.GetFiles(directory, "*.json");
            }
            catch (DirectoryNotFoundException)
            {
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// Ellenőrzi, hogy teljes mappaútvonalat kaptunk-e.
        /// </summary>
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

        /// <summary>
        /// Ellenőrzi, hogy a megadott JSON-mező tömb-e.
        /// </summary>
        private static bool HasArray(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.Array;
        }
    }
}
