using Npgsql;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineFullExecutionIntegrationTests
{
    [PostgreSqlMetadataFact]
    public async Task DeclaredVariablesAndBothIfBranchesRunInsideWholeFunctionWithoutChangingSource()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("report", "f", $$"""
            CREATE FUNCTION {{f.Schema}}.report(p_customer integer, p_floor numeric, p_paid boolean)
            RETURNS TABLE(order_id integer, amount numeric) LANGUAGE plpgsql STABLE AS $body$
            DECLARE v_floor numeric := p_floor;
            BEGIN
                IF p_customer < 0 THEN RAISE EXCEPTION 'Invalid customer'; END IF;
                IF p_paid THEN
                    RETURN QUERY SELECT o.id, o.amount FROM {{f.Schema}}.orders o
                    WHERE o.customer_id = p_customer AND o.amount >= v_floor AND o.status IN ('paid', 'paid') ORDER BY o.id;
                ELSE
                    RETURN QUERY SELECT o.id, o.amount FROM {{f.Schema}}.orders o
                    WHERE o.customer_id = p_customer AND o.amount >= v_floor ORDER BY o.id;
                END IF;
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, RewriteStatus(source),
            [new("Fizetett rendelés", ["1", "0", "true"]), new("Mindkét státusz", ["1", "0", "false"])], 3);

        var report = await new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request);

        Assert.Equal(request.Fingerprint, report.RequestFingerprint);
        Assert.True(report.Completed, report.Message);
        Assert.True(report.CanApply, Describe(report));
        Assert.Equal(2, report.Cases.Count);
        Assert.All(report.Cases, result =>
        {
            Assert.Equal(ResultCheckStatus.MatchingRows, result.ResultCheck.Status);
            Assert.True(result.HasObservableResult);
            Assert.Equal(3, result.Benchmark!.Samples.Count);
        });
        Assert.Equal(source, await f.Definition(routine));
        Assert.Equal(f.Baseline, await f.TableRows());
    }

    [PostgreSqlMetadataFact]
    public async Task LoopSelectIntoAndDryRunProcedureCompareWritesAndNoticesThenRestoreData()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("recalculate", "p", $$"""
            CREATE PROCEDURE {{f.Schema}}.recalculate(p_customer integer, p_dry_run boolean)
            LANGUAGE plpgsql AS $body$
            DECLARE v_order record; v_total numeric; v_count integer := 0;
            BEGIN
                FOR v_order IN
                    SELECT o.id FROM {{f.Schema}}.orders o
                    WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid') ORDER BY o.id
                LOOP
                    SELECT coalesce(sum(i.quantity * i.price), 0) INTO v_total
                    FROM {{f.Schema}}.items i WHERE i.order_id = v_order.id;
                    IF NOT p_dry_run THEN
                        UPDATE {{f.Schema}}.orders SET amount = v_total WHERE id = v_order.id;
                    END IF;
                    v_count := v_count + 1;
                END LOOP;
                RAISE NOTICE 'Processed: %, dry run: %', v_count, p_dry_run;
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, RewriteStatus(source),
            [new("Dry run", ["1", "true"]), new("Módosító ág", ["1", "false"])], 3);

        var report = await new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request);

        Assert.True(report.CanApply, Describe(report));
        Assert.All(report.Cases, result =>
        {
            Assert.True(result.HasObservableResult);
            Assert.True(result.ComparedTableCount >= 1);
            Assert.Equal(ResultCheckStatus.MatchingRows, result.ResultCheck.Status);
        });
        Assert.Equal(source, await f.Definition(routine));
        Assert.Equal(f.Baseline, await f.TableRows());
    }

    [PostgreSqlMetadataFact]
    public async Task ChangedWholeFunctionOutputIsRejectedEvenWhenBothDefinitionsExecute()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("read_ids", "f", $$"""
            CREATE FUNCTION {{f.Schema}}.read_ids(p_customer integer) RETURNS SETOF integer LANGUAGE plpgsql STABLE AS $body$
            BEGIN
                RETURN QUERY SELECT o.id FROM {{f.Schema}}.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid') ORDER BY o.id;
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        string replacement = RewriteStatus(source).Replace("SELECT o.id", "SELECT o.id + 100", StringComparison.Ordinal);
        var request = new RoutineTestRequest(routine, source, replacement, [new("Eltérő eredmény", ["1"])], 3);

        var report = await new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request);

        Assert.False(report.CanApply);
        Assert.Contains(report.Cases, result => result.ResultCheck.Status == ResultCheckStatus.Different);
        Assert.Equal(source, await f.Definition(routine));
        Assert.Equal(f.Baseline, await f.TableRows());
    }

    [PostgreSqlMetadataFact]
    public async Task NoOutputNoNoticeAndNoDataChangeDoesNotClaimVerifiedEquivalence()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("no_observable_output", "p", $$"""
            CREATE PROCEDURE {{f.Schema}}.no_observable_output(p_customer integer) LANGUAGE plpgsql AS $body$
            DECLARE v_count bigint;
            BEGIN
                SELECT count(*) INTO v_count FROM {{f.Schema}}.orders o
                WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, RewriteStatus(source), [new("Nincs kimenet", ["1"])], 3);

        var report = await new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request);

        Assert.True(report.Completed, report.Message);
        Assert.False(report.CanApply);
        var result = Assert.Single(report.Cases);
        Assert.False(result.HasObservableResult);
        Assert.Equal(ResultCheckStatus.Inconclusive, result.ResultCheck.Status);
        Assert.Equal(source, await f.Definition(routine));
    }

    [PostgreSqlMetadataFact]
    public async Task ProcedureOutParametersAreComparedAsWholeCallResults()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("customer_summary", "p", $$"""
            CREATE PROCEDURE {{f.Schema}}.customer_summary(IN p_customer integer, OUT total numeric, OUT item_count bigint)
            LANGUAGE plpgsql AS $body$
            BEGIN
                SELECT coalesce(sum(o.amount), 0), count(*) INTO total, item_count
                FROM {{f.Schema}}.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, RewriteStatus(source), [new("OUT értékek", ["1"])], 3);

        var report = await new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request);

        Assert.True(report.CanApply, Describe(report));
        Assert.True(Assert.Single(report.Cases).HasObservableResult);
        Assert.Equal(source, await f.Definition(routine));
        Assert.Equal(f.Baseline, await f.TableRows());
    }

    [PostgreSqlMetadataFact]
    public async Task PreCancelledRunDoesNotChangeSourceOrTables()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("cancel_probe", "f", $$"""
            CREATE FUNCTION {{f.Schema}}.cancel_probe(p_customer integer) RETURNS SETOF integer LANGUAGE plpgsql STABLE AS $body$
            BEGIN RETURN QUERY SELECT o.id FROM {{f.Schema}}.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid'); END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, RewriteStatus(source), [new("Megszakított", ["1"])], 3);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request, cancellationToken: cancellation.Token));

        Assert.Equal(source, await f.Definition(routine));
        Assert.Equal(f.Baseline, await f.TableRows());
    }

    [PostgreSqlMetadataFact]
    public async Task CandidateFailureAfterUpdateRestoresDataAndKeepsSourceDefinition()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("failure_probe", "p", $$"""
            CREATE PROCEDURE {{f.Schema}}.failure_probe(p_customer integer) LANGUAGE plpgsql AS $body$
            BEGIN
                UPDATE {{f.Schema}}.orders SET amount = amount + 1 WHERE customer_id = p_customer;
                RAISE NOTICE 'Completed';
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        string replacement = source.Replace("RAISE NOTICE 'Completed'", "RAISE EXCEPTION 'Candidate failed after update'", StringComparison.Ordinal);
        var request = new RoutineTestRequest(routine, source, replacement, [new("Hiba írás után", ["1"])], 3);

        var report = await new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request);

        Assert.False(report.Completed);
        Assert.False(report.CanApply);
        var result = Assert.Single(report.Cases);
        Assert.Null(result.Benchmark);
        Assert.Contains("Candidate failed after update", result.Message);
        Assert.Equal(source, await f.Definition(routine));
        Assert.Equal(f.Baseline, await f.TableRows());
    }

    [PostgreSqlMetadataFact]
    public async Task CancellationDuringWholeRoutineRestoresEarlierWrites()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("running_cancel_probe", "p", $$"""
            CREATE PROCEDURE {{f.Schema}}.running_cancel_probe(p_customer integer) LANGUAGE plpgsql AS $body$
            DECLARE v_count bigint := 0;
            BEGIN
                UPDATE {{f.Schema}}.orders SET amount = amount + 1 WHERE customer_id = p_customer;
                FOR v_index IN 1..1000000000 LOOP v_count := v_count + 1; END LOOP;
                RAISE NOTICE 'Count: %', v_count;
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, source, [new("Futás közben megszakítva", ["1"])], 3);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var progress = new CallbackProgress(message =>
        {
            if (message.StartsWith("Teljes rutin tesztelése:", StringComparison.Ordinal)) cancellation.CancelAfter(TimeSpan.FromMilliseconds(200));
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request, progress, cancellation.Token));

        Assert.Equal(source, await f.Definition(routine));
        Assert.Equal(f.Baseline, await f.TableRows());
    }

    [PostgreSqlMetadataFact]
    public async Task UserOverloadWithAllowedBuiltinNameIsRejectedBeforeSequenceEffect()
    {
        await using var f = await Fixture.Create();
        await f.Execute($$"""
            CREATE SEQUENCE {{f.Schema}}.external_counter;
            CREATE FUNCTION {{f.Schema}}.lower(integer) RETURNS bigint LANGUAGE sql VOLATILE
            AS 'SELECT nextval(''{{f.Schema}}.external_counter''::regclass)';
            """);
        var routine = await f.CreateRoutine("unsafe_overload", "p", $$"""
            CREATE PROCEDURE {{f.Schema}}.unsafe_overload() LANGUAGE plpgsql AS $body$
            BEGIN
                PERFORM lower(42);
                RAISE NOTICE 'Completed';
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, source, [new("Custom lower overload", [])], 3);

        await Assert.ThrowsAsync<InvalidOperationException>(() => new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request));

        Assert.False((bool)(await f.Scalar($"SELECT is_called FROM {f.Schema}.external_counter"))!);
        Assert.Equal(source, await f.Definition(routine));
        Assert.Equal(f.Baseline, await f.TableRows());
    }

    [PostgreSqlMetadataFact]
    public async Task InheritedTableWritesAreRejectedBeforeTouchingChildRows()
    {
        await using var f = await Fixture.Create();
        await f.Execute($$"""
            CREATE TABLE {{f.Schema}}.child_orders(extra integer) INHERITS ({{f.Schema}}.orders);
            INSERT INTO {{f.Schema}}.child_orders VALUES (4, 1, 15, 'paid', 99);
            """);
        string baseline = await f.TableRows();
        var routine = await f.CreateRoutine("update_inheritance", "p", $$"""
            CREATE PROCEDURE {{f.Schema}}.update_inheritance() LANGUAGE plpgsql AS $body$
            BEGIN
                UPDATE {{f.Schema}}.orders SET amount = amount + 1;
                RAISE NOTICE 'Updated';
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, source, [new("Inherited child", [])], 3);

        await Assert.ThrowsAsync<InvalidOperationException>(() => new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request));

        Assert.Equal(baseline, await f.TableRows());
        Assert.Equal(source, await f.Definition(routine));
    }

    [PostgreSqlMetadataFact]
    public async Task VoidFunctionEarlyReturnIsNotMistakenForObservableQueryOutput()
    {
        await using var f = await Fixture.Create();
        var routine = await f.CreateRoutine("no_result", "f", $$"""
            CREATE FUNCTION {{f.Schema}}.no_result(p_customer integer) RETURNS void LANGUAGE plpgsql AS $body$
            BEGIN
                IF p_customer > 0 THEN RETURN; END IF;
                PERFORM 1;
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        var request = new RoutineTestRequest(routine, source, source, [new("Early void return", ["1"])], 3);

        var report = await new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request);

        Assert.True(report.Completed, Describe(report));
        Assert.False(report.CanApply);
        var result = Assert.Single(report.Cases);
        Assert.False(result.HasObservableResult);
        Assert.Equal(ResultCheckStatus.Inconclusive, result.ResultCheck.Status);
        Assert.Equal(source, await f.Definition(routine));
    }

    [PostgreSqlMetadataFact]
    public async Task DeferredForeignKeyFailureIsCheckedBeforeRollbackAndNeverReportedAsEquivalent()
    {
        await using var f = await Fixture.Create();
        await f.Execute($$"""
            CREATE TABLE {{f.Schema}}.customers(id integer PRIMARY KEY);
            INSERT INTO {{f.Schema}}.customers VALUES (1), (2);
            ALTER TABLE {{f.Schema}}.orders ADD CONSTRAINT order_customer_fk FOREIGN KEY(customer_id)
                REFERENCES {{f.Schema}}.customers(id) DEFERRABLE INITIALLY DEFERRED;
            """);
        var routine = await f.CreateRoutine("deferred_constraint", "p", $$"""
            CREATE PROCEDURE {{f.Schema}}.deferred_constraint() LANGUAGE plpgsql AS $body$
            BEGIN
                UPDATE {{f.Schema}}.orders SET amount = amount + 1 WHERE id = 1;
                RAISE NOTICE 'Updated';
            END;
            $body$;
            """);
        string source = await f.Definition(routine);
        string replacement = source.Replace("amount = amount + 1", "customer_id = 999", StringComparison.Ordinal);
        var request = new RoutineTestRequest(routine, source, replacement, [new("Deferred FK violation", [])], 3);

        var report = await new PostgreSqlRoutineTestService().TestAsync(f.Options, f.Password, request);

        Assert.False(report.Completed);
        Assert.False(report.CanApply);
        Assert.Equal(ResultCheckStatus.Inconclusive, Assert.Single(report.Cases).ResultCheck.Status);
        Assert.Equal(f.Baseline, await f.TableRows());
        Assert.Equal(source, await f.Definition(routine));
    }

    private sealed class CallbackProgress(Action<string> callback) : IProgress<string>
    {
        public void Report(string value) => callback(value);
    }

    private static string RewriteStatus(string definition) => definition.Replace("o.status IN ('paid', 'paid')", "o.status = 'paid'", StringComparison.Ordinal);
    private static string Describe(RoutineTestReport report) => report.Message + " " + string.Join(" | ", report.Cases.Select(result => result.Name + ": " + result.Message));

    private sealed class Fixture(NpgsqlConnection connection, DatabaseConnectionOptions options, string password, string schema) : IAsyncDisposable
    {
        public DatabaseConnectionOptions Options => options;
        public string Password => password;
        public string Schema => schema;
        public string Baseline { get; private set; } = "";
        public async Task Execute(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
        public async Task<object?> Scalar(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            return await command.ExecuteScalarAsync();
        }
        public async Task<DatabaseRoutine> CreateRoutine(string name, string kind, string definition)
        {
            await Execute(definition);
            var catalog = new PostgreSqlRoutineCatalogService();
            return Assert.Single((await catalog.SearchAsync(options, password, name, schema)).Where(routine => routine.Name == name && routine.Kind == kind));
        }
        public async Task<string> Definition(DatabaseRoutine routine) =>
            (await new PostgreSqlRoutineCatalogService().GetDefinitionAsync(options, password, routine))!;
        public async Task<string> TableRows()
        {
            await using var command = new NpgsqlCommand($"SELECT jsonb_agg(to_jsonb(o) ORDER BY o.id)::text FROM {schema}.orders o", connection);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        public static async Task<Fixture> Create()
        {
            var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
            string schema = "routine_full_test_" + Guid.NewGuid().ToString("N");
            var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            var options = new DatabaseConnectionOptions { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
            var fixture = new Fixture(connection, options, builder.Password ?? "", schema);
            try
            {
                await fixture.Execute($"""
                    CREATE SCHEMA {schema};
                    CREATE TABLE {schema}.orders(id integer PRIMARY KEY, customer_id integer, amount numeric, status text);
                    CREATE TABLE {schema}.items(order_id integer, quantity integer, price numeric);
                    INSERT INTO {schema}.orders VALUES (1, 1, 10, 'paid'), (2, 1, 7, 'new'), (3, 2, 8, 'paid');
                    INSERT INTO {schema}.items VALUES (1, 2, 12.5), (1, 1, 4), (2, 1, 7), (3, 4, 5);
                    """);
                fixture.Baseline = await fixture.TableRows();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync()
        {
            try { await Execute($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
            finally { await connection.DisposeAsync(); }
        }
    }
}
