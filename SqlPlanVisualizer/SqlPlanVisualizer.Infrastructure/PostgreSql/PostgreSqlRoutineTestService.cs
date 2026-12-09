using System.Data;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Npgsql;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Runs entire routine copies in an explicitly selected test database. Every invocation restores its starting rows.</summary>
public sealed class PostgreSqlRoutineTestService : IRoutineTestService
{
    private const int MaxCases = 20;
    private const long MaxRows = 500_000, MaxBytes = 128 * 1024 * 1024;

    public async Task<RoutineTestReport> TestAsync(DatabaseConnectionOptions options, string password, RoutineTestRequest request,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.MeasurementPairs is not (3 or 5)) throw new ArgumentOutOfRangeException(nameof(request.MeasurementPairs));
        if (request.Cases.Count is < 1 or > MaxCases) throw new ArgumentException($"Egy futásban 1–{MaxCases} teszteset adható meg.");
        request = request with { Cases = request.Cases.Select(test => new RoutineTestCase(test.Name, test.Arguments.ToArray())).ToArray() };
        var original = RoutineExecutionInspection.Inspect(request.OriginalDefinition, request.Routine);
        var candidate = RoutineExecutionInspection.Inspect(request.ReplacementDefinition, request.Routine);
        if (original.Shape() != candidate.Shape()) throw new InvalidOperationException("A javaslat megváltoztatná a rutin nevét, paramétereit vagy egyéb beállításait.");
        string prefix = "spv_test_" + Guid.NewGuid().ToString("N");
        string beforeSchema = prefix + "_a", afterSchema = prefix + "_b";
        // Validate every argument before opening a database connection.
        var invocations = request.Cases.Select(test => (Test: test, Before: original.Invocation(beforeSchema, test.Arguments), After: candidate.Invocation(afterSchema, test.Arguments))).ToArray();
        var snapshot = options.Copy();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        var token = deadline.Token;
        await using var connection = new NpgsqlConnection(PostgreSqlConnectionStringFactory.Create(snapshot, password));
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var reports = new List<RoutineCaseTestReport>();
        DateTimeOffset captured = DateTimeOffset.UtcNow;
        try
        {
            await Execute("SET LOCAL statement_timeout = '15s'; SET LOCAL lock_timeout = '3s'; SET LOCAL check_function_bodies = on; SET LOCAL client_min_messages = notice; SET LOCAL DateStyle = 'ISO, YMD'; SET LOCAL extra_float_digits = 3", connection, transaction, token);
            await using (var path = new NpgsqlCommand("SELECT pg_catalog.set_config('search_path', 'pg_catalog, ' || pg_catalog.quote_ident($1) || ', pg_temp', true)", connection, transaction))
            {
                path.Parameters.AddWithValue(snapshot.Schema);
                await path.ExecuteScalarAsync(token);
            }
            await CheckExecutionEnvironment(original, candidate, snapshot.Schema, connection, transaction, token);
            var tables = await ValidateTables(original, candidate, connection, transaction, token);
            await CheckExecutionEnvironment(original, candidate, snapshot.Schema, connection, transaction, token);
            foreach (var table in tables)
                await Execute($"LOCK TABLE ONLY {table.SqlName} IN SHARE ROW EXCLUSIVE MODE", connection, transaction, token);
            var baseline = await CaptureTables(tables, connection, transaction, token);
            await Execute($"CREATE SCHEMA {RoutineExecutionInspection.Quote(beforeSchema)}; CREATE SCHEMA {RoutineExecutionInspection.Quote(afterSchema)}", connection, transaction, token);
            await Execute(original.CloneDefinition(beforeSchema), connection, transaction, token);
            await Execute(candidate.CloneDefinition(afterSchema), connection, transaction, token);
            if (tables.Count == 0) await Execute("SET TRANSACTION READ ONLY", connection, transaction, token);

            foreach (var invocation in invocations)
            {
                token.ThrowIfCancellationRequested();
                string caseName = string.IsNullOrWhiteSpace(invocation.Test.Name) ? $"{reports.Count + 1}. teszteset" : invocation.Test.Name;
                progress?.Report($"Teljes rutin tesztelése: {caseName}");
                try
                {
                    var first = await Run(invocation.Before, tables, connection, transaction, token);
                    var second = await Run(invocation.After, tables, connection, transaction, token);
                    bool observable = !original.ReturnsVoid && first.Rows > 0 && first.Columns > 0 || first.NoticeCount > 0 || HasChanges(baseline, first.TableStates);
                    bool matching = first.SameResult(second);
                    var samples = new List<BenchmarkSample>();
                    for (int round = 1; round <= request.MeasurementPairs; round++)
                    {
                        bool originalFirst = round % 2 == 1;
                        progress?.Report($"{caseName}: {round}/{request.MeasurementPairs}. mérési pár");
                        var a = await Run(originalFirst ? invocation.Before : invocation.After, tables, connection, transaction, token);
                        var b = await Run(originalFirst ? invocation.After : invocation.Before, tables, connection, transaction, token);
                        var before = originalFirst ? a : b;
                        var after = originalFirst ? b : a;
                        matching &= before.SameResult(after) && first.SameResult(before) && second.SameResult(after);
                        observable |= !original.ReturnsVoid && before.Rows > 0 && before.Columns > 0 || before.NoticeCount > 0 || HasChanges(baseline, before.TableStates);
                        samples.Add(new(round, originalFirst, before.Milliseconds, after.Milliseconds));
                    }
                    string message = !matching ? "Az eredmények, üzenetek vagy adatváltozások eltértek. Ez a teszteset nem igazolta az átírást."
                        : !observable ? "A rutin lefutott, de nem adott vissza eredményt vagy üzenetet, és nem változtatott adatot. Ebből még nem igazolható az átírás."
                        : tables.Count > 0 ? "A teljes rutin eredménye, üzenetei és adatváltozásai megegyeztek."
                        : "A teljes rutin eredménye és üzenetei megegyeztek.";
                    var status = !matching ? ResultCheckStatus.Different : observable ? ResultCheckStatus.MatchingRows : ResultCheckStatus.Inconclusive;
                    reports.Add(new(caseName, new(status, message, first.Rows, second.Rows), new QueryBenchmark(samples), message, observable, tables.Count));
                }
                catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException)
                {
                    token.ThrowIfCancellationRequested();
                    DiagnosticLog.Default.Write("RoutineTest.Case", ex);
                    string message = ex is PostgresException databaseError
                        ? $"A teljes rutin tesztje megállt: {databaseError.MessageText} ({databaseError.SqlState}). A teszt adatváltozásait visszaállítottuk."
                        : ex.Message;
                    reports.Add(new(caseName, new(ResultCheckStatus.Inconclusive, message), null, message));
                }
            }
        }
        finally
        {
            // No COMMIT path exists: original routine and baseline data are never persisted by the test service.
            using var rollback = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await transaction.RollbackAsync(rollback.Token); } catch { /* Connection disposal also aborts the transaction. */ }
        }
        string target = $"{snapshot.Host}:{snapshot.Port}/{snapshot.Database} · {snapshot.Schema}";
        string summary = reports.All(report => report.Verified) ? $"Mind a(z) {reports.Count} teljes rutinteszt sikeres. A tesztmásolatokat és az adatváltozásokat eltávolítottuk."
            : $"{reports.Count(report => report.Verified)}/{reports.Count} teszteset igazolta az átírást. A részleteket a teszteseteknél látod.";
        return new(request.Fingerprint, reports, captured, target, summary);
    }

    private sealed record Table(uint Oid, string Schema, string Name)
    {
        public string SqlName => RoutineExecutionInspection.Quote(Schema) + "." + RoutineExecutionInspection.Quote(Name);
    }
    private sealed record TableState(uint Oid, long Rows, string Hash);
    private sealed record Observation(long Rows, int Columns, string OutputHash, int NoticeCount, string NoticeHash, IReadOnlyList<TableState> TableStates, double Milliseconds)
    {
        public bool SameResult(Observation other) => Rows == other.Rows && Columns == other.Columns && OutputHash == other.OutputHash &&
            NoticeCount == other.NoticeCount && NoticeHash == other.NoticeHash && TableStates.SequenceEqual(other.TableStates);
    }

    private static async Task<IReadOnlyList<Table>> ValidateTables(RoutineExecutionInspection original, RoutineExecutionInspection candidate,
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        var writeRefs = original.WrittenTables.Concat(candidate.WrittenTables).ToHashSet();
        var insertRefs = original.InsertedTables.Concat(candidate.InsertedTables).ToHashSet();
        var tables = new Dictionary<uint, Table>();
        var references = new Queue<RoutineTableReference>(original.Tables.Concat(candidate.Tables).Concat(writeRefs).Distinct());
        var inspected = new HashSet<RoutineTableReference>();
        while (references.TryDequeue(out var reference))
        {
            if (!inspected.Add(reference)) continue;
            string name = (reference.Schema is null ? "" : RoutineExecutionInspection.Quote(reference.Schema) + ".") + RoutineExecutionInspection.Quote(reference.Name);
            const string sql = """
                SELECT c.oid, n.nspname, c.relname, c.relkind::text, c.relrowsecurity OR c.relforcerowsecurity, c.relhasrules,
                    EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a JOIN pg_catalog.pg_type t ON t.oid=a.atttypid JOIN pg_catalog.pg_namespace nt ON nt.oid=t.typnamespace
                            WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped AND (nt.nspname<>'pg_catalog' OR t.typtype='d')),
                    EXISTS (SELECT 1 FROM pg_catalog.pg_trigger tr JOIN pg_catalog.pg_proc p ON p.oid=tr.tgfoid JOIN pg_catalog.pg_namespace np ON np.oid=p.pronamespace
                            WHERE tr.tgrelid=c.oid AND tr.tgenabled<>'D' AND NOT (tr.tgisinternal AND np.nspname='pg_catalog' AND p.proname IN
                            ('RI_FKey_check_ins','RI_FKey_check_upd','RI_FKey_noaction_del','RI_FKey_noaction_upd','RI_FKey_restrict_del','RI_FKey_restrict_upd'))),
                    EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a WHERE a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped AND a.attgenerated<>''),
                    EXISTS (SELECT 1 FROM pg_catalog.pg_attrdef ad WHERE ad.adrelid=c.oid) OR
                    EXISTS (SELECT 1 FROM pg_catalog.pg_attribute a WHERE a.attrelid=c.oid AND a.attidentity<>''),
                    EXISTS (SELECT 1 FROM pg_catalog.pg_inherits inheritance WHERE inheritance.inhparent=c.oid OR inheritance.inhrelid=c.oid),
                    EXISTS (SELECT 1 FROM pg_catalog.pg_index i JOIN pg_catalog.pg_opclass op ON op.oid = ANY(i.indclass) JOIN pg_catalog.pg_namespace no ON no.oid=op.opcnamespace
                            WHERE i.indrelid=c.oid AND no.nspname<>'pg_catalog'),
                    (SELECT am.amname FROM pg_catalog.pg_am am WHERE am.oid=c.relam)
                FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace WHERE c.oid=pg_catalog.to_regclass($1)
                """;
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue(name);
            await using var reader = await command.ExecuteReaderAsync(token);
            if (!await reader.ReadAsync(token))
            {
                if (reference.Schema is null && (original.CteNames.Contains(reference.Name) || candidate.CteNames.Contains(reference.Name))) continue;
                throw new InvalidOperationException($"A tesztadatbázisból hiányzik a(z) {name} tábla. Előbb készítsd elő a tesztadatokat.");
            }
            uint oid = reader.GetFieldValue<uint>(0);
            bool writes = writeRefs.Contains(reference);
            if (writes && (reader.GetString(1).StartsWith("pg_", StringComparison.Ordinal) || reader.GetString(1) == "information_schema"))
                throw new InvalidOperationException("Rendszertáblát módosító rutin nem tesztelhető.");
            if (reader.GetString(3) != "r" || reader.GetBoolean(4) || reader.GetBoolean(5) || reader.GetBoolean(6) || reader.GetBoolean(10) || reader.GetBoolean(11) || reader.GetString(12) != "heap")
                throw new InvalidOperationException($"A(z) {name} nézetet, idegen táblát, saját típust vagy egyéni sorjogosultságot használ. A teljes tesztje még nem támogatott.");
            if (writes && (reader.GetString(3) != "r" || reader.GetBoolean(7) || reader.GetBoolean(8)))
                throw new InvalidOperationException($"A(z) {name} módosítását trigger, partíció vagy számított oszlop befolyásolja. Ezt a teljes rutinteszt még nem kezeli.");
            if (insertRefs.Contains(reference) && reader.GetBoolean(9))
                throw new InvalidOperationException($"A(z) {name} beszúrása alapértelmezett vagy sorozatból származó értéket használhat. Ezt a teljes rutinteszt még nem kezeli.");
            if (writes) tables.TryAdd(oid, new(oid, reader.GetString(1), reader.GetString(2)));
            await reader.DisposeAsync();
            await using var expressions = new NpgsqlCommand("""
                SELECT pg_catalog.pg_get_expr(i.indexprs, i.indrelid) FROM pg_catalog.pg_index i WHERE i.indrelid=$1 AND i.indexprs IS NOT NULL
                UNION ALL SELECT pg_catalog.pg_get_expr(i.indpred, i.indrelid) FROM pg_catalog.pg_index i WHERE i.indrelid=$1 AND i.indpred IS NOT NULL
                UNION ALL SELECT pg_catalog.pg_get_expr(c.conbin, c.conrelid) FROM pg_catalog.pg_constraint c WHERE c.conrelid=$1 AND c.conbin IS NOT NULL
                """, connection, transaction);
            expressions.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Oid, oid);
            await using (var expressionReader = await expressions.ExecuteReaderAsync(token))
                while (await expressionReader.ReadAsync(token)) original.InspectSql("SELECT " + expressionReader.GetString(0));
            // Built-in FK check/restrict triggers can read related indexes. Inspect those relations too,
            // even when they are not named in the routine body; they never become write targets here.
            if (writeRefs.Count > 0)
            {
                await using var related = new NpgsqlCommand("""
                    SELECT DISTINCT n.nspname, t.relname FROM pg_catalog.pg_constraint c
                    JOIN pg_catalog.pg_class t ON t.oid = CASE WHEN c.conrelid=$1 THEN c.confrelid ELSE c.conrelid END
                    JOIN pg_catalog.pg_namespace n ON n.oid=t.relnamespace
                    WHERE c.contype='f' AND (c.conrelid=$1 OR c.confrelid=$1)
                    """, connection, transaction);
                related.Parameters.AddWithValue(NpgsqlTypes.NpgsqlDbType.Oid, oid);
                await using var relatedReader = await related.ExecuteReaderAsync(token);
                while (await relatedReader.ReadAsync(token)) references.Enqueue(new(relatedReader.GetString(0), relatedReader.GetString(1)));
            }
        }
        if (tables.Count > 20) throw new InvalidOperationException("Egy teljes rutinteszt legfeljebb 20 módosított táblát hasonlít össze.");
        return tables.Values.OrderBy(table => table.Oid).ToArray();
    }

    private static async Task CheckExecutionEnvironment(RoutineExecutionInspection original, RoutineExecutionInspection candidate, string schema,
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        const string sql = """
            SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_event_trigger WHERE evtenabled <> 'D'),
                EXISTS (SELECT 1 FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname=$1 AND p.proname=ANY($2)),
                EXISTS (SELECT 1 FROM pg_catalog.pg_operator o JOIN pg_catalog.pg_namespace n ON n.oid=o.oprnamespace WHERE n.nspname=$1 AND o.oprname=ANY($3))
            """;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(schema);
        command.Parameters.AddWithValue(original.CalledFunctions.Concat(candidate.CalledFunctions).Distinct().ToArray());
        command.Parameters.AddWithValue(original.UsedOperators.Concat(candidate.UsedOperators).Distinct().ToArray());
        await using var reader = await command.ExecuteReaderAsync(token);
        await reader.ReadAsync(token);
        if (reader.GetBoolean(0)) throw new InvalidOperationException("A tesztadatbázis aktív DDL-eseménytriggert tartalmaz. Ebben a környezetben nem készítünk automatikus rutinmásolatot.");
        if (reader.GetBoolean(1) || reader.GetBoolean(2)) throw new InvalidOperationException("A tesztséma a rutinban használt függvényt vagy operátort saját változattal egészíti ki. Ennek teljes tesztje még nem támogatott.");
    }

    private static async Task<Observation> Run(string sql, IReadOnlyList<Table> tables, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await transaction.SaveAsync("routine_invocation", token);
        using var output = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var notices = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int noticeCount = 0;
        long rows = 0, bytes = 0;
        int columns = 0;
        void Notice(object? sender, NpgsqlNoticeEventArgs args)
        {
            noticeCount++;
            Append(notices, args.Notice.InvariantSeverity); Append(notices, args.Notice.SqlState); Append(notices, args.Notice.MessageText);
        }
        connection.Notice += Notice;
        try
        {
            var watch = Stopwatch.StartNew();
            await using (var command = new NpgsqlCommand(sql, connection, transaction) { AllResultTypesAreUnknown = true })
            await using (var reader = await command.ExecuteReaderAsync(token))
            {
                do
                {
                    columns += reader.FieldCount;
                    for (int field = 0; field < reader.FieldCount; field++) { Append(output, reader.GetName(field)); Append(output, reader.GetDataTypeName(field)); }
                    while (await reader.ReadAsync(token))
                    {
                        if (++rows > MaxRows) throw new InvalidOperationException("A rutin eredménye túl nagy a teljes összehasonlításhoz. Használj szűkebb tesztesetet.");
                        for (int field = 0; field < reader.FieldCount; field++)
                        {
                            string? value = await reader.IsDBNullAsync(field, token) ? null : reader.GetString(field);
                            bytes += value is null ? 0 : Encoding.UTF8.GetByteCount(value);
                            if (bytes > MaxBytes) throw new InvalidOperationException("A rutin eredménye túl nagy a teljes összehasonlításhoz. Használj szűkebb tesztesetet.");
                            Append(output, value);
                        }
                    }
                } while (await reader.NextResultAsync(token));
            }
            watch.Stop();
            // Deferred foreign-key checks normally happen at commit; this test never commits.
            // Force them now so a rolled-back invocation cannot hide a constraint failure.
            await Execute("SET CONSTRAINTS ALL IMMEDIATE", connection, transaction, token);
            connection.Notice -= Notice;
            var state = await CaptureTables(tables, connection, transaction, token);
            return new(rows, columns, Convert.ToHexString(output.GetHashAndReset()), noticeCount, Convert.ToHexString(notices.GetHashAndReset()), state, watch.Elapsed.TotalMilliseconds);
        }
        finally
        {
            connection.Notice -= Notice;
            using var rollback = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await transaction.RollbackAsync("routine_invocation", rollback.Token);
            await transaction.ReleaseAsync("routine_invocation", rollback.Token);
        }
    }

    private static async Task<IReadOnlyList<TableState>> CaptureTables(IReadOnlyList<Table> tables, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        var result = new List<TableState>();
        foreach (var table in tables)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long rows = 0, bytes = 0;
            await using var command = new NpgsqlCommand($"SELECT pg_catalog.row_to_json(t)::text FROM ONLY {table.SqlName} t ORDER BY pg_catalog.row_to_json(t)::text COLLATE \"C\"", connection, transaction);
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                string value = reader.GetString(0); bytes += Encoding.UTF8.GetByteCount(value);
                if (++rows > MaxRows || bytes > MaxBytes) throw new InvalidOperationException("A módosított tábla túl nagy a teljes összehasonlításhoz. Használj kisebb tesztadatbázist.");
                Append(hash, value);
            }
            result.Add(new(table.Oid, rows, Convert.ToHexString(hash.GetHashAndReset())));
        }
        return result;
    }
    private static bool HasChanges(IReadOnlyList<TableState> baseline, IReadOnlyList<TableState> actual) => !baseline.SequenceEqual(actual);
    private static void Append(IncrementalHash hash, string? text)
    {
        byte[] bytes = text is null ? [] : Encoding.UTF8.GetBytes(text);
        hash.AppendData(BitConverter.GetBytes(text is null ? -1 : bytes.Length));
        hash.AppendData(bytes);
    }
    private static async Task Execute(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(token);
    }
}
