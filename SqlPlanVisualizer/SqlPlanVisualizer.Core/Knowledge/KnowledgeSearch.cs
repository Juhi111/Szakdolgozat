using System.Globalization;
using System.Text;

namespace SqlPlanVisualizer.Core.Knowledge;

internal static class KnowledgeSearch
{
    // Az ékezet nélküli keresés Windows NLS és Linux ICU mellett is azonos legyen.
    internal static string Fold(string value) => string.Concat(value.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant();
}
