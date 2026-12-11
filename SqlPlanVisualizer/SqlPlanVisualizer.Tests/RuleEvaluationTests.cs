using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

[CollectionDefinition("Rule evaluation", DisableParallelization = true)]
public sealed class RuleEvaluationCollection { }

[Collection("Rule evaluation")]
public sealed class RuleEvaluationTests
{
    private const string DisplaySchema = "spv_rule_evaluation";

    [RuleEvaluationFact]
    [Trait("Category", "Evaluation")]
    public async Task ExportMeasuredCorpus()
    {
        string output = Path.GetFullPath(Environment.GetEnvironmentVariable("SQLPLAN_RULE_EVALUATION_OUTPUT")!);
        var source = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        string schema = "spv_eval_" + Guid.NewGuid().ToString("N");
        var options = new DatabaseConnectionOptions
        {
            Host = source.Host!, Port = source.Port, Database = source.Database!, Username = source.Username!,
            Schema = schema,
            TlsMode = source.SslMode switch
            {
                SslMode.Disable => DatabaseTlsMode.Disable,
                SslMode.VerifyFull => DatabaseTlsMode.VerifyFull,
                _ => throw new InvalidOperationException("A mérési kapcsolathoz explicit SSL Mode=Disable vagy SSL Mode=VerifyFull szükséges.")
            }
        };
        string password = source.Password ?? "";
        string setup = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "Evaluation", "setup.sql"));
        var rows = new List<EvaluationRow>();
        var context = new Dictionary<string, string>
        {
            ["captured_at_utc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["source_revision"] = Environment.GetEnvironmentVariable("SQLPLAN_EVALUATION_REVISION") ?? "Nincs megadva",
            ["runtime"] = RuntimeInformation.FrameworkDescription,
            ["client_os"] = RuntimeInformation.OSDescription,
            ["client_visible_processors"] = Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture),
            ["data"] = "customers=5000; orders=50000; nullable_orders=50001; nincs véletlen adatgenerálás",
            ["measurement"] = "5 váltott sorrendű mérési pár, egy bemelegítő pár után; csak olvasható REPEATABLE READ",
            ["application_overrides"] = $"search_path=pg_catalog,<mérési séma>,pg_temp; statement_timeout: metadata={RewriteMeasurementLimits.MetadataTimeoutMilliseconds}ms, " +
                $"verification={RewriteMeasurementLimits.Default.ResultCheckTimeoutMilliseconds}ms, measurement={RewriteMeasurementLimits.Default.PlanTimeoutMilliseconds}ms; lock_timeout=3s"
        };
        await using var connection = new NpgsqlConnection(source.ConnectionString);
        await connection.OpenAsync();
        async Task Execute(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
        try
        {
            await Execute(setup.Replace("__SCHEMA__", schema));
            await using (var command = new NpgsqlCommand("SELECT version(), name, setting, unit FROM pg_catalog.pg_settings WHERE name IN ('work_mem','shared_buffers','effective_cache_size','random_page_cost','seq_page_cost','jit','max_parallel_workers_per_gather','TimeZone','DateStyle') ORDER BY name", connection))
            await using (var reader = await command.ExecuteReaderAsync())
                while (await reader.ReadAsync())
                {
                    context["postgresql"] = reader.GetString(0);
                    context[reader.GetString(1)] = reader.GetString(2) + (reader.IsDBNull(3) ? "" : " " + reader.GetString(3));
                }
            var references = new[] { "customers", "orders", "nullable_orders" }.Select(name => new DatabaseTableReference(schema, name)).ToArray();
            var snapshot = await new PostgreSqlIndexMetadataService().LoadSnapshotAsync(options, password, references);
            var tables = new List<DatabaseTableMetadata>();
            foreach (var reference in references)
                tables.Add(await snapshot.GetTableAsync(options, password, reference) ?? throw new InvalidOperationException("A mérési tábla metaadata hiányzik."));
            var rules = SqlRewriteRuleFactory.CreateDefault(tables);
            var preflight = new SqlRewriteComparisonService(new PostgreSqlExplainService(), new SqlAnalysisService([]), new PlanAnalysisService([]),
                new PostgreSqlMetadataService(), new PostgreSqlIndexMetadataService());
            foreach (var item in Corpus(schema))
            {
                var row = new EvaluationRow(item.Id, item.Rule, item.ExpectSuggestion, item.Reason, Normalize(item.Sql, schema));
                rows.Add(row);
                try
                {
                    var suggestions = rules.SelectMany(rule => rule.Suggest(item.Sql)).Where(s => s.RuleId == item.Rule).ToArray();
                    row.SuggestionCount = suggestions.Length;
                    if (suggestions.Length != 1)
                        continue;
                    var suggestion = suggestions[0];
                    row.SuggestedSql = Normalize(suggestion.SuggestedSql, schema);
                    row.Alternative = suggestion.IsAlternative;
                    // A negatív kontrollnál véletlenül megjelenő javaslatot sem futtatjuk automatikusan.
                    if (!item.ExpectSuggestion)
                        continue;
                    var metadata = await preflight.CheckSuggestionMetadataAsync(suggestion, options, password);
                    row.MetadataStatus = metadata.Status.ToString();
                    if (metadata.BlocksExecution)
                    {
                        row.Error = metadata.Message;
                        continue;
                    }
                    var report = await new PostgreSqlRewriteExecutionService().RunMeasuredAsync(options, password, item.Sql, suggestion.SuggestedSql, 5);
                    row.Execution = report with
                    {
                        OriginalPlanJson = Normalize(report.OriginalPlanJson, schema),
                        SuggestedPlanJson = Normalize(report.SuggestedPlanJson, schema)
                    };
                    row.OriginalShape = OperatorTree(report.OriginalPlanJson);
                    row.SuggestedShape = OperatorTree(report.SuggestedPlanJson);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    row.Error = Normalize(ex.Message, schema);
                }
            }
            Directory.CreateDirectory(output);
            await File.WriteAllTextAsync(Path.Combine(output, "setup.sql"), setup.Replace("__SCHEMA__", DisplaySchema));
            await File.WriteAllTextAsync(Path.Combine(output, "report.json"), JsonSerializer.Serialize(new { Context = context, Cases = rows }, new JsonSerializerOptions { WriteIndented = true }));
            await File.WriteAllTextAsync(Path.Combine(output, "summary.csv"), Csv(rows));
            await File.WriteAllTextAsync(Path.Combine(output, "report.md"), Markdown(context, rows));
            Assert.All(rows, row =>
            {
                Assert.True(row.Error is null, $"{row.Id}: {row.Error}");
                Assert.Equal(row.ExpectSuggestion ? 1 : 0, row.SuggestionCount);
                if (!row.ExpectSuggestion)
                    return;
                Assert.NotNull(row.Execution);
                Assert.Equal(ResultCheckStatus.MatchingRows, row.Execution.ResultCheck.Status);
                Assert.True(row.Execution.ResultCheck.OriginalRows > 0, $"{row.Id}: az üres eredmény nem megfelelő pozitív kontroll.");
                Assert.Equal(5, row.Execution.Benchmark.Samples.Count);
            });
        }
        finally
        {
            await Execute($"DROP SCHEMA IF EXISTS {schema} CASCADE");
        }
    }

    private static IReadOnlyList<EvaluationCase> Corpus(string schema) =>
    [
        new("date-cast-positive", "DATE_CAST_RANGE_REWRITE", true, "Napi szűrés beépített timestamp oszlopon.", $"SELECT o.id, o.amount FROM {schema}.orders o WHERE o.ordered_at::date = DATE '2024-06-15'"),
        new("date-cast-negative", "DATE_CAST_RANGE_REWRITE", false, "A nem ISO dátumszöveg értelmezése DateStyle-függő.", $"SELECT o.id FROM {schema}.orders o WHERE o.ordered_at::date = DATE '06/07/2024'"),
        new("date-trunc-positive", "DATE_TRUNC_RANGE_REWRITE", true, "A havi határ időszakkezdő.", $"SELECT o.id FROM {schema}.orders o WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-06-01'"),
        new("date-trunc-negative", "DATE_TRUNC_RANGE_REWRITE", false, "A havi határ nem időszakkezdő; ehhez a literálmintához nincs átírás.", $"SELECT o.id FROM {schema}.orders o WHERE date_trunc('month', o.ordered_at) = TIMESTAMP '2024-06-02'"),
        new("having-positive", "HAVING_GROUP_KEY_REWRITE", true, "Közvetlen csoportosító oszlop szűrése.", $"SELECT c.cohort, count(*) AS n FROM {schema}.customers c GROUP BY c.cohort HAVING c.cohort = 3"),
        new("having-negative", "HAVING_GROUP_KEY_REWRITE", false, "Az aggregált eredmény szűrését nem helyezhetjük a csoportosítás elé.", $"SELECT c.cohort, count(*) AS n FROM {schema}.customers c GROUP BY c.cohort HAVING count(*) > 10"),
        new("not-in-positive", "NOT_IN_EXISTS_REWRITE", true, "Mindkét bigint kulcs NOT NULL; a belső halmaz ismétlődéseket is tartalmaz.", $"SELECT c.id FROM {schema}.customers c WHERE c.id NOT IN (SELECT o.customer_id FROM {schema}.orders o)"),
        new("not-in-negative", "NOT_IN_EXISTS_REWRITE", false, "A belső kulcs nullázható és tartalmaz NULL-t.", $"SELECT c.id FROM {schema}.customers c WHERE c.id NOT IN (SELECT o.customer_id FROM {schema}.nullable_orders o)"),
        new("left-anti-positive", "LEFT_JOIN_ANTI_REWRITE", true, "A jobb oldali IS NULL egy garantáltan nem NULL kulcsot vizsgál.", $"SELECT c.id FROM {schema}.customers c LEFT JOIN {schema}.orders o ON o.customer_id = c.id WHERE o.id IS NULL"),
        new("left-anti-negative", "LEFT_JOIN_ANTI_REWRITE", false, "A jobb oldali IS NULL nullázható, nem kapcsolási oszlopra vonatkozik.", $"SELECT c.id FROM {schema}.customers c LEFT JOIN {schema}.orders o ON o.customer_id = c.id WHERE o.amount IS NULL"),
        new("distinct-key-positive", "REDUNDANT_DISTINCT_REWRITE", true, "A teljes elsődleges kulcs szerepel a kimenetben.", $"SELECT DISTINCT c.id, c.name FROM {schema}.customers c"),
        new("distinct-key-negative", "REDUNDANT_DISTINCT_REWRITE", false, "Az ismétlődő csoportkód nem egyedi kulcs.", $"SELECT DISTINCT c.cohort FROM {schema}.customers c"),
        new("row-number-positive", "DISTINCT_ROW_NUMBER_REWRITE", true, "Ismétlődő csoportkódok DISTINCT-je; külön választható alternatíva.", $"SELECT DISTINCT c.cohort FROM {schema}.customers c"),
        new("row-number-negative", "DISTINCT_ROW_NUMBER_REWRITE", false, "Változó értékű függvény; az alternatív átírás szándékosan kimarad.", $"SELECT DISTINCT random() AS sample FROM {schema}.customers c")
    ];

    private static string OperatorTree(string json)
    {
        using var document = JsonDocument.Parse(json);
        string Visit(JsonElement node)
        {
            string[] identity = ["Node Type", "Join Type", "Strategy", "Relation Name", "Index Name", "Parent Relationship", "Parallel Aware"];
            string label = string.Join(";", identity.Where(name => node.TryGetProperty(name, out _)).Select(name => $"{name}={node.GetProperty(name)}"));
            return label + (node.TryGetProperty("Plans", out var children) ? "(" + string.Join(",", children.EnumerateArray().Select(Visit)) + ")" : "");
        }
        return Visit(document.RootElement[0].GetProperty("Plan"));
    }

    private static string Csv(IEnumerable<EvaluationRow> rows)
    {
        static string Cell(object? value) => "\"" + (Convert.ToString(value, CultureInfo.InvariantCulture) ?? "").Replace("\"", "\"\"") + "\"";
        var text = new StringBuilder("case,rule,expected_suggestion,suggestions,alternative,metadata,result,rows,original_median_ms,suggested_median_ms,same_operator_tree,error\n");
        foreach (var row in rows)
            text.AppendLine(string.Join(",", new object?[] { row.Id, row.Rule, row.ExpectSuggestion, row.SuggestionCount, row.Alternative, row.MetadataStatus,
                row.Execution?.ResultCheck.Status, row.Execution?.ResultCheck.OriginalRows, row.Execution?.Benchmark.OriginalMedian,
                row.Execution?.Benchmark.SuggestedMedian, row.SameOperatorTree, row.Error }.Select(Cell)));
        return text.ToString();
    }

    private static string Markdown(Dictionary<string, string> context, IReadOnlyList<EvaluationRow> rows)
    {
        static string Safe(string? value) => (value ?? "—").Replace("|", "\\|").Replace("\r", "").Replace("\n", " ");
        static string Number(double? value) => value?.ToString("F3", CultureInfo.InvariantCulture) ?? "—";
        int positive = rows.Count(row => row.ExpectSuggestion), negative = rows.Count - positive;
        int found = rows.Count(row => row.ExpectSuggestion && row.SuggestionCount > 0);
        int unexpected = rows.Count(row => !row.ExpectSuggestion && row.SuggestionCount > 0);
        int matched = rows.Count(row => row.Execution?.ResultCheck.Status == ResultCheckStatus.MatchingRows);
        var text = new StringBuilder("# SQL-átírások kontrollált értékelése\n\n");
        text.AppendLine($"{positive} pozitív és {negative} negatív kontroll. Felismert pozitív: {found}/{positive}; nem várt javaslat a negatívakon: {unexpected}/{negative}; ellenőrzött eredményegyezés: {matched}/{positive}.\n");
        text.AppendLine("Ezek kézzel kiválasztott kontrollok, nem független, reprezentatív lekérdezésminta. A számok a minták elvárt felismerését jellemzik; nem általános precision/recall, biztonsági garancia vagy tartós gyorsulás.\n");
        text.AppendLine("| Eset | Javaslat / elvárt | Eredmény | Eredeti ms | Javasolt ms | Azonos műveletfa |\n| --- | --- | --- | ---: | ---: | --- |");
        foreach (var row in rows)
            text.AppendLine($"| {row.Id} | {row.SuggestionCount} / {(row.ExpectSuggestion ? 1 : 0)} | {Safe(row.Error ?? row.Execution?.ResultCheck.Status.ToString() ?? "Nem futtattuk")} | {Number(row.Execution?.Benchmark.OriginalMedian)} | {Number(row.Execution?.Benchmark.SuggestedMedian)} | {(row.SameOperatorTree is bool same ? same ? "igen" : "nem" : "—")} |");
        text.AppendLine("\nA műveletfa-egyezés a művelettípusok, kapcsolási/aggregálási módok, táblák, indexek és gyermekágak azonossága. Nem hasonlítja össze a feltételeket, becsléseket, költségeket és időket, így nem bizonyít teljes tervazonosságot.\n");
        text.AppendLine("## Mérési környezet\n\n| Adat | Érték |\n| --- | --- |");
        foreach (var entry in context)
            text.AppendLine($"| {entry.Key} | {Safe(entry.Value)} |");
        text.AppendLine("\nA felsorolt szerverbeállítások a felkészítő kapcsolatból származnak; az alkalmazás mérési tranzakciójának külön beállításait az application_overrides sor mutatja. A kliens processzorszáma nem a PostgreSQL-szerver hardverleírása.\n");
        foreach (var row in rows)
        {
            text.AppendLine($"## {row.Id}\n\nSzabály: `{row.Rule}`. {row.Reason}\n\n```sql\n{row.OriginalSql}\n```\n");
            if (row.SuggestedSql is not null)
                text.AppendLine($"Javaslat{(row.Alternative ? " (választható alternatíva)" : "")}:\n\n```sql\n{row.SuggestedSql}\n```\n");
            if (row.Execution is { } execution)
                text.AppendLine(execution.Benchmark.BriefAssessment(execution.ResultCheck) + "\n");
            if (row.Error is not null)
                text.AppendLine("Hiba: " + Safe(row.Error) + "\n");
        }
        text.AppendLine("A `report.json` megőrzi az öt mérési párt, az eredményellenőrzést és a valóban mért, mediánhoz legközelebbi terveket. A `setup.sql` az adatokat reprodukálja. A SQL-ek és tervek sémanevét az export olvashatóság céljából egységesíti; az éles mérés saját, később törölt sémában történt.");
        return text.ToString();
    }

    private static string Normalize(string value, string schema) => value.Replace(schema, DisplaySchema, StringComparison.Ordinal);
    private sealed record EvaluationCase(string Id, string Rule, bool ExpectSuggestion, string Reason, string Sql);
    private sealed record EvaluationRow(string Id, string Rule, bool ExpectSuggestion, string Reason, string OriginalSql)
    {
        public int SuggestionCount { get; set; }
        public string? SuggestedSql { get; set; }
        public bool Alternative { get; set; }
        public string? MetadataStatus { get; set; }
        public RewriteExecutionReport? Execution { get; set; }
        public string? OriginalShape { get; set; }
        public string? SuggestedShape { get; set; }
        public bool? SameOperatorTree => OriginalShape is null || SuggestedShape is null ? null : OriginalShape == SuggestedShape;
        public string? Error { get; set; }
    }
}

public sealed class RuleEvaluationFactAttribute : FactAttribute
{
    public RuleEvaluationFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SQLPLAN_RULE_EVALUATION_OUTPUT")))
            Skip = "A mérési összeállításhoz SQLPLAN_METADATA_TEST_CONNECTION és SQLPLAN_RULE_EVALUATION_OUTPUT szükséges; saját tesztsémát hoz létre és töröl.";
    }
}
