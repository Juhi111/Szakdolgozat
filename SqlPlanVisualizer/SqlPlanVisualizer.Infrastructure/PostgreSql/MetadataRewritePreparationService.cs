using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>A normál SQL és a rutinból kiemelt SELECT-ek azonos katalógusfeloldással kapnak átírásokat.</summary>
public sealed class MetadataRewritePreparationService(IDatabaseIndexMetadataService metadata) : ISqlRewritePreparationService
{
    public async Task<SqlRewritePreparationResult> SuggestAsync(string document, SqlStatementSummary statement,
        DatabaseConnectionOptions options, string password, CancellationToken token = default)
    {
        var (tables, notices) = await LoadAsync([document], options.Copy(), password, token);
        var suggestions = await Task.Run(() => new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(tables))
            .SuggestCombinedStatement(document, statement, token), token);
        token.ThrowIfCancellationRequested();
        return new(suggestions, notices);
    }

    internal async Task<RoutineOptimizationPlan> PrepareRoutineAsync(RoutineSource source, RoutineOptimizationPlanner planner,
        DatabaseConnectionOptions options, string password, CancellationToken token = default)
    {
        var snapshot = options.Copy();
        var document = await Task.Run(() => planner.Extract(source), token);
        token.ThrowIfCancellationRequested();
        if (document.Queries.Count == 0) return planner.Rewrite(document, token);
        // A tárolt törzs séma nélküli neve más hívó keresési útvonalán mást jelenthet. Itt nem rögzítjük át a sémát.
        var qualified = await Task.Run(() => document.Queries.Select(query => query.Sql).Where(sql => RelationalRewriteRule.TableReferences(sql)
            .All(reference => reference.Schema is not null)).ToArray(), token);
        var (tables, loadedNotices) = await LoadAsync(qualified, snapshot, password, token);
        IReadOnlyList<string> notices = qualified.Length == document.Queries.Count ? loadedNotices : loadedNotices.Append(
            "Séma nélküli táblanevet használó rutin-SELECT-hez nem készítünk kulcsokra épülő átírást: a tábla a hívó keresési útvonalától függhet.").ToArray();
        var activePlanner = tables.Count == 0 ? planner : new RoutineOptimizationPlanner(new(SqlRewriteRuleFactory.CreateDefault(tables)));
        var plan = await Task.Run(() => activePlanner.Rewrite(document, token), token);
        token.ThrowIfCancellationRequested();
        return notices.Count == 0 ? plan : plan with { Notices = plan.Notices.Concat(notices).Distinct().ToArray() };
    }

    private async Task<(IReadOnlyList<DatabaseTableMetadata> Tables, IReadOnlyList<string> Notices)> LoadAsync(
        IEnumerable<string> queries, DatabaseConnectionOptions options, string password, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var references = await Task.Run(() => queries.SelectMany(RelationalRewriteRule.TableReferences).Distinct().ToArray(), token);
        if (references.Length == 0) return ([], []);
        var notices = new List<string>();
        if (references.Length > PostgreSqlIndexMetadataService.MaximumTables) notices.Add($"Legfeljebb {PostgreSqlIndexMetadataService.MaximumTables} tábla adatait vizsgáljuk; a többihez nem készül kulcsokra épülő átírás.");
        try
        {
            IDatabaseIndexMetadataService reader = metadata;
            if (metadata is PostgreSqlIndexMetadataService postgres)
            {
                var snapshot = await postgres.LoadSnapshotAsync(options, password, references, token);
                reader = snapshot;
                notices.AddRange(snapshot.Errors);
            }
            var resolved = new Dictionary<DatabaseTableReference, DatabaseTableMetadata?>();
            foreach (var reference in references.Take(PostgreSqlIndexMetadataService.MaximumTables))
            {
                token.ThrowIfCancellationRequested();
                resolved[reference] = await reader.GetTableAsync(options, password, reference, token);
                if (resolved[reference] is null)
                    notices.Add("Egy érintett tábla adatai nem érhetők el; az arra épülő átírásokat kihagytuk.");
            }
            var bindings = new AnalysisMetadataSnapshotReader(options, resolved);
            var tables = new List<DatabaseTableMetadata>();
            foreach (var reference in resolved.Keys)
            {
                var table = await bindings.GetTableAsync(options, password, reference, token);
                if (table is not null && !tables.Any(t => t.Schema == table.Schema && t.Table == table.Table)) tables.Add(table);
            }
            return (tables, notices.Distinct().ToArray());
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException)
        {
            token.ThrowIfCancellationRequested();
            DiagnosticLog.Default.Write("RewritePreparation.Metadata", ex);
            return ([], ["A táblaadatok lekérése nem sikerült. Csak az ezek nélkül elkészíthető átírásokat mutatjuk; ellenőrizd a kapcsolatot és a jogosultságokat."]);
        }
    }
}
