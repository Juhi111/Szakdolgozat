using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Friss katalógusadatokból újragenerálja a javaslatot; ismeretlen feltétellel nem engedi futni.</summary>
internal static class RelationalRewritePreflight
{
    /// <summary>Friss táblapillanatképből újragenerálja a relációs átírást, és pontosan egyező javaslatot enged tovább.</summary>
    public static async Task<RewriteMetadataCheck> CheckAsync(SqlRewriteSuggestion suggestion, DatabaseConnectionOptions options,
        string password, IDatabaseIndexMetadataService? service, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!RuleCatalog.EngineRewrites.Any(rule => rule.RuleId == suggestion.RuleId))
            return Failed("A javaslat átíró szabálya nem ismert. Kérj új elemzést.");
        try
        {
            var references = RelationalRewriteRule.TableReferences(suggestion.OriginalSql);
            service ??= new PostgreSqlIndexMetadataService();
            var snapshot = await MetadataSnapshotLoader.LoadAsync(service, options, password, references, token);
            foreach (var reference in references)
                if (await snapshot.GetTableAsync(options, password, reference, token) is null)
                    return Failed("A szükséges táblaadatok nem érhetők el. A javaslatot nem futtatjuk; kérj új elemzést.");
            token.ThrowIfCancellationRequested();
            bool valid = SqlRewriteRuleFactory.Create(suggestion.RuleId, snapshot.Tables).Suggest(suggestion.OriginalSql)
                .Any(s => s.RequiresRelationalMetadata && s.RuleId == suggestion.RuleId && s.SuggestedSql == suggestion.SuggestedSql);
            return valid
                ? new(MetadataCheckStatus.Passed, "A kulcs-, típus- és NULL-feltételeket friss adatbázisadatokkal újra ellenőriztük.", CheckedAt: DateTimeOffset.UtcNow,
                    Source: $"{options.Host}:{options.Port}/{options.Database}; felhasználó: {options.Username}")
                : Failed("A javaslat feltételei már nem igazolhatók, vagy a javasolt SQL megváltozott. Kérj új elemzést.");
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException or FormatException)
        {
            token.ThrowIfCancellationRequested();
            return Failed("A friss adatbázis-ellenőrzés nem sikerült. A javaslatot nem futtatjuk; ellenőrizd a kapcsolatot és a jogosultságokat.");
        }
    }
    private static RewriteMetadataCheck Failed(string message) => new(MetadataCheckStatus.Failed, message);
}
