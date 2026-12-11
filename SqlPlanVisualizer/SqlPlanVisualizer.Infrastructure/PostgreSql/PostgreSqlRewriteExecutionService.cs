using System.Data;
using Npgsql;
using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Teljes sorhalmaz-ellenőrzés és ismételt mérés közös, csak olvasható adatpillanatban.</summary>
public sealed class PostgreSqlRewriteExecutionService : IRewriteExecutionService
{
    public const int MeasurementPairs = 5;
    private readonly RewriteMeasurementLimits _limits;
    private readonly bool _strictRoutineReads;
    private readonly string[] _routineInputNames;

    public PostgreSqlRewriteExecutionService(bool strictRoutineReads = false, IReadOnlyCollection<string>? routineInputNames = null)
        : this(RewriteMeasurementLimits.Default, strictRoutineReads, routineInputNames) { }

    internal PostgreSqlRewriteExecutionService(int resultCheckTimeoutMilliseconds, bool strictRoutineReads = false,
        IReadOnlyCollection<string>? routineInputNames = null)
        : this(new RewriteMeasurementLimits(resultCheckTimeoutMilliseconds), strictRoutineReads, routineInputNames) { }

    internal PostgreSqlRewriteExecutionService(RewriteMeasurementLimits limits, bool strictRoutineReads = false,
        IReadOnlyCollection<string>? routineInputNames = null)
    {
        _limits = limits ?? throw new ArgumentNullException(nameof(limits));
        _strictRoutineReads = strictRoutineReads;
        _routineInputNames = routineInputNames?.ToArray() ?? [];
    }

    public Task<RewriteExecutionReport> RunAsync(DatabaseConnectionOptions options, string password, string originalSql,
        string suggestedSql, CancellationToken cancellationToken = default)
        => RunMeasuredAsync(options, password, originalSql, suggestedSql, MeasurementPairs, null, cancellationToken);

    public async Task<RewriteExecutionReport> RunMeasuredAsync(DatabaseConnectionOptions options, string password, string originalSql,
        string suggestedSql, int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (measurementPairs is not (3 or 5))
            throw new ArgumentOutOfRangeException(nameof(measurementPairs));
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Schema);
        cancellationToken.ThrowIfCancellationRequested();
        if (_strictRoutineReads)
        {
            RoutineSelectSafetyGuard.ValidateSyntax(originalSql);
            RoutineSelectSafetyGuard.ValidateSyntax(suggestedSql);
        }
        string original = Normalize(originalSql), suggested = Normalize(suggestedSql);
        var snapshot = options.Copy();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var executionTimeout = _limits.ExecutionTimeout(measurementPairs);
        deadline.CancelAfter(executionTimeout);
        var token = deadline.Token;
        string phase = "Kapcsolódás az adatbázishoz";
        QueryResultCheck? completedCheck = null;
        try
        {
            var connectionString = new NpgsqlConnectionStringBuilder(PostgreSqlConnectionStringFactory.Create(snapshot, password))
            { CommandTimeout = RewriteMeasurementLimits.MetadataCommandTimeoutSeconds };
            await using var source = NpgsqlDataSource.Create(connectionString.ConnectionString);
            await using var connection = await source.OpenConnectionAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
            phase = "A mérés előkészítése";
            await ExecuteAsync($"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '{RewriteMeasurementLimits.MetadataTimeoutMilliseconds}ms'; SET LOCAL lock_timeout = '3s';", connection, transaction, token);
            await using (var setup = new NpgsqlCommand("""
                SELECT pg_catalog.set_config('search_path', 'pg_catalog, ' || pg_catalog.quote_ident($1) || ', pg_temp', true)
                FROM pg_catalog.pg_namespace WHERE nspname = $1 AND pg_catalog.has_schema_privilege(oid, 'USAGE')
                """, connection, transaction))
            {
                setup.Parameters.AddWithValue(snapshot.Schema);
                if (await setup.ExecuteScalarAsync(token) is not string)
                    throw new InvalidOperationException("A megadott séma nem létezik, vagy nincs hozzá használati jogosultság.");
            }
            if (_strictRoutineReads)
                await RoutineSelectSafetyGuard.ValidateEnvironmentAsync(original, suggested, snapshot.Schema, connection, transaction, token, _routineInputNames);
            var captured = DateTimeOffset.UtcNow;
            phase = "Az eredményegyezés ellenőrzése";
            progress?.Report("Eredményazonosság ellenőrzése…");
            var check = await CheckResultsAsync(original, suggested, connection, transaction, token);
            completedCheck = check;
            // Csak használható tranzakción állítjuk vissza; hibás kapcsolatnál a takarítás nem fedheti el az eredeti hibát.
            await ExecuteAsync($"SET LOCAL statement_timeout = '{_limits.PlanTimeoutMilliseconds}ms'", connection, transaction, token);
            // Bemelegítés: mindkét változat lefut, de idejük nem kerül a minták közé.
            phase = "Az eredeti SELECT bemelegítése";
            progress?.Report("Bemelegítés: eredeti SQL…");
            await ReadPlanAsync(original, connection, transaction, token);
            phase = "A javasolt SELECT bemelegítése";
            progress?.Report("Bemelegítés: javasolt SQL…");
            await ReadPlanAsync(suggested, connection, transaction, token);
            var samples = new List<BenchmarkSample>();
            var originalPlans = new List<(string Json, double Time)>();
            var suggestedPlans = new List<(string Json, double Time)>();
            for (int round = 1; round <= measurementPairs; round++)
            {
                token.ThrowIfCancellationRequested();
                bool originalFirst = round % 2 == 1;
                phase = $"Mérési pár: {round}/{measurementPairs}, {(originalFirst ? "eredeti" : "javasolt")} SELECT";
                progress?.Report($"Mérési pár: {round}/{measurementPairs} — {(originalFirst ? "eredeti" : "javasolt")} SQL fut…");
                var first = await ReadPlanAsync(originalFirst ? original : suggested, connection, transaction, token);
                phase = $"Mérési pár: {round}/{measurementPairs}, {(originalFirst ? "javasolt" : "eredeti")} SELECT";
                progress?.Report($"Mérési pár: {round}/{measurementPairs} — {(originalFirst ? "javasolt" : "eredeti")} SQL fut…");
                var second = await ReadPlanAsync(originalFirst ? suggested : original, connection, transaction, token);
                var before = originalFirst ? first : second;
                var after = originalFirst ? second : first;
                originalPlans.Add(before);
                suggestedPlans.Add(after);
                samples.Add(new(round, originalFirst, before.Time, after.Time));
            }
            var benchmark = new QueryBenchmark(samples);
            // Valóban mért tervek: a saját mediánjukhoz legközelebb eső minták.
            string beforeJson = originalPlans.MinBy(p => Math.Abs(p.Time - benchmark.OriginalMedian)).Json;
            string afterJson = suggestedPlans.MinBy(p => Math.Abs(p.Time - benchmark.SuggestedMedian)).Json;
            phase = "A mérés lezárása";
            await transaction.RollbackAsync(token);
            return new(check, benchmark, beforeJson, afterJson, captured);
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DiagnosticLog.Default.Write("RewriteExecution.Measure", ex);
            var error = deadline.IsCancellationRequested
                ? new DatabaseOperationException($"{phase}: az ellenőrzés és mérés teljes, {executionTimeout.TotalSeconds:0} másodperces időkorlátja lejárt.", null, true, ex)
                : DatabaseServiceBoundary.CreateError(ex, phase);
            throw new RewriteExecutionException(error, completedCheck);
        }
    }

    private static string Normalize(string sql)
    {
        new ExplainQueryValidator().Validate(sql);
        var parsed = new PostgreSqlQueryParser().Parse(sql);
        var result = Parser.Deparse(parsed);
        if (result.Error is not null || string.IsNullOrWhiteSpace(result.Value))
            throw new InvalidOperationException("Az SQL nem készíthető elő az összehasonlításhoz.");
        // Az AST-ből előállított egyetlen utasításban nincs záró megjegyzés vagy második parancs.
        return result.Value.Trim().TrimEnd(';');
    }

    private async Task<QueryResultCheck> CheckResultsAsync(string original, string suggested, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await transaction.SaveAsync("result_check", token);
        try
        {
            var before = await ReadColumnsAsync(original, connection, transaction, token);
            var after = await ReadColumnsAsync(suggested, connection, transaction, token);
            if (!before.SequenceEqual(after))
                return new(ResultCheckStatus.Different, "A két eredmény oszlopnevei vagy adattípusai eltérnek.");
            await ExecuteAsync($"SET LOCAL statement_timeout = '{_limits.ResultCheckTimeoutMilliseconds}ms'", connection, transaction, token);
            string a = "original_" + Guid.NewGuid().ToString("N"), b = "suggested_" + Guid.NewGuid().ToString("N");
            // EXCEPT ALL: a duplikációk darabszáma és a NULL-ok is részei az összehasonlításnak.
            string sql = $"""
                WITH {a} AS MATERIALIZED ({original}), {b} AS MATERIALIZED ({suggested})
                SELECT (SELECT count(*) FROM {a}), (SELECT count(*) FROM {b}),
                    EXISTS (SELECT * FROM {a} EXCEPT ALL SELECT * FROM {b}) OR
                    EXISTS (SELECT * FROM {b} EXCEPT ALL SELECT * FROM {a})
                """;
            await using var command = new NpgsqlCommand(sql, connection, transaction) { CommandTimeout = _limits.ResultCheckCommandTimeoutSeconds };
            await using var reader = await command.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            bool different = reader.GetBoolean(2);
            return new(different ? ResultCheckStatus.Different : ResultCheckStatus.MatchingRows,
                different ? "A két lekérdezés eltérő sorokat vagy eltérő számú ismétlődést adott vissza." : "A visszaadott sorok és ismétlődéseik megegyeztek.", reader.GetInt64(0), reader.GetInt64(1));
        }
        catch (PostgresException ex) when (ex.SqlState is "42883" or "0A000" or "42804" or "42P21" or "57014")
        {
            token.ThrowIfCancellationRequested();
            DiagnosticLog.Default.Write("ResultVerification", ex);
            await transaction.RollbackAsync("result_check", token);
            return new(ResultCheckStatus.Inconclusive, ex.SqlState == "57014"
                ? "Az eredményellenőrzés időkorlát miatt nem fejeződött be. A futásidők ettől még megmérhetők."
                : "Az eredmény adattípusa vagy összehasonlítási szabálya nem támogatja ezt az ellenőrzést. Egyezést nem állapítottunk meg.");
        }
    }

    private static async Task<List<(string Name, uint Type)>> ReadColumnsAsync(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand($"SELECT * FROM ({sql}) AS result_columns LIMIT 0", connection, transaction)
        { CommandTimeout = RewriteMeasurementLimits.MetadataCommandTimeoutSeconds };
        await using var reader = await command.ExecuteReaderAsync(token);
        return Enumerable.Range(0, reader.FieldCount).Select(i => (reader.GetName(i), reader.GetPostgresType(i).OID)).ToList();
    }

    private async Task<(string Json, double Time)> ReadPlanAsync(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("EXPLAIN (ANALYZE, BUFFERS, VERBOSE, SETTINGS, FORMAT JSON)\n" + sql, connection, transaction)
        { CommandTimeout = _limits.PlanCommandTimeoutSeconds };
        if (await command.ExecuteScalarAsync(token) is not string json)
            throw new InvalidOperationException("Nem érkezett végrehajtási terv.");
        var plan = new PostgreSqlPlanService().ParsePlans(json).Single();
        if (plan.ExecutionTime is not double time || !double.IsFinite(time) || time < 0)
            throw new InvalidOperationException("A mérési kör nem adott érvényes futásidőt.");
        return (json, time);
    }

    private static async Task ExecuteAsync(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(token);
    }
}
