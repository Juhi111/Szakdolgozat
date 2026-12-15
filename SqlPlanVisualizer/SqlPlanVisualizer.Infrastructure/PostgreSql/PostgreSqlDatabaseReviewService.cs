using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Egy séma korlátozott, külön indítható katalógusvizsgálata. Nem olvas alkalmazásadatokat és nem futtat DDL-t.</summary>
public sealed class PostgreSqlDatabaseReviewService : IDatabaseReviewService
{
    public const int MaximumTables = PostgreSqlIndexMetadataService.MaximumTables;
    public async Task<IndexAssessmentSnapshot> ReviewAsync(DatabaseConnectionOptions options, string password, string schema, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        var snapshot = options.Copy();
        snapshot.Schema = schema;
        var references = new List<DatabaseTableReference>();
        await using (var source = NpgsqlDataSource.Create(PostgreSqlConnectionStringFactory.Create(snapshot, password)))
        await using (var connection = await source.OpenConnectionAsync(token))
        {
            await using var command = new NpgsqlCommand("SELECT nspname FROM pg_catalog.pg_namespace WHERE nspname=$1 AND pg_catalog.has_schema_privilege(oid,'USAGE')", connection);
            command.Parameters.AddWithValue(schema);
            if (await command.ExecuteScalarAsync(token) is null)
                throw new InvalidOperationException("A séma nem létezik, vagy nincs hozzá használati jogosultság.");
            await using var tables = new NpgsqlCommand($"SELECT c.relname FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname=$1 AND c.relkind IN ('r','p','m') AND pg_catalog.has_table_privilege(c.oid,'SELECT') ORDER BY c.relname LIMIT {MaximumTables + 1}", connection);
            tables.Parameters.AddWithValue(schema);
            await using var reader = await tables.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
                references.Add(new(schema, reader.GetString(0)));
        }
        var notices = new List<string> { "Általános, katalógusokra és meglévő statisztikákra épülő vizsgálat. Nem futtatunk táblaszintű adatszkennelést, ANALYZE-t vagy indexlétrehozást. Az észrevételek nem bizonyítják az aktuális SQL gyorsulását. Csak SELECT jogosultsággal elérhető táblákat vizsgálunk." };
        if (references.Count > MaximumTables)
            notices.Add($"Részleges vizsgálat: az első {MaximumTables} tábla szerepel, névsorrendben. A séma további tábláit nem ellenőriztük.");
        var selected = references.Take(MaximumTables).ToArray();
        var loaded = await new PostgreSqlIndexMetadataService().LoadSnapshotAsync(snapshot, password, selected, token);
        notices.AddRange(loaded.Errors);
        var items = new List<IndexAssessmentItem>();
        foreach (var reference in selected)
        {
            token.ThrowIfCancellationRequested();
            var table = await loaded.GetTableAsync(snapshot, password, reference, token);
            if (table is null)
            {
                notices.Add($"{reference.Schema}.{reference.Table}: az adatok nem elérhetők.");
                continue;
            }
            items.Add(new(table.DisplayName, "Tábla és tárolt statisztikák", table.Statistics.Description));
            foreach (var index in table.Indexes.Where(i => !i.IsUsable))
                items.Add(new(table.DisplayName, "Ellenőrizendő indexállapot", index.Name + ": " + index.StateText));
            if (table.Indexes.Count == 0)
                items.Add(new(table.DisplayName, "Nincs index a leltárban", "Kis vagy ritkán olvasott táblán ez megfelelő lehet. Indexet a tényleges lekérdezések és írási terhelés alapján érdemes választani."));
            foreach (var finding in ForeignKeyIndexAnalysis.Evaluate(table, new PlanNode()))
                items.Add(new(table.DisplayName, finding.Title, finding.Description)
                {
                    RuleId = finding.RuleId,
                    SuggestedSql = finding.SuggestedSql,
                    Assessment = finding.Assessment
                });
        }
        notices.Add($"Feldolgozásra kiválasztott táblák: {selected.Length}. A jogosultság miatt kihagyott táblákra nem teszünk megállapítást.");
        return new(DateTimeOffset.Now, $"{snapshot.Host}:{snapshot.Port}/{snapshot.Database}; séma: {schema}; felhasználó: {snapshot.Username}", items, notices);
    }
}
