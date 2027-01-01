using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Interfaces;

/// <summary>Az átírás előtt lekéri a szükséges katalógusadatokat; a felhasználó SELECT-jét nem futtatja.</summary>
public interface ISqlRewritePreparationService
{
    /// <summary>Az egyértelműen feloldható oszlopok metaadataival készít javaslatokat és előkészítési üzeneteket.</summary>
    Task<SqlRewritePreparationResult> SuggestAsync(string document, SqlStatementSummary statement,
        DatabaseConnectionOptions options, string password, CancellationToken token = default);
}

public sealed record SqlRewritePreparationResult(IReadOnlyList<SqlRewriteSuggestion> Suggestions, IReadOnlyList<string> Notices);
