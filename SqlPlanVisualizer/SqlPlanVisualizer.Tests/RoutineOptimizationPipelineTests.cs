using Npgsql;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineOptimizationPipelineTests
{
    [Fact]
    public void SingleSqlRoutineKeepsParametersInReplacement()
    {
        var plan = Prepare("sql_report", "f", """
            CREATE FUNCTION routine_lab.sql_report(p_customer integer) RETURNS SETOF integer LANGUAGE sql STABLE AS $body$
            SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            $body$;
            """);

        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));
        Assert.Equal("sql", plan.Language);
        Assert.Equal("p_customer", Assert.Single(plan.Parameters).Name);
        var change = Assert.Single(plan.Changes);
        Assert.Contains("p_customer", change.SuggestedSql);
        Assert.DoesNotContain("'paid', 'paid'", change.SuggestedSql);
        Assert.Contains("p_customer", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void MultiStatementSqlRoutineUsesOneWholeDefinitionPlan()
    {
        var plan = Prepare("sql_steps", "f", """
            CREATE FUNCTION routine_lab.sql_steps(p_customer integer) RETURNS SETOF integer LANGUAGE sql AS $body$
            -- First SELECT deliberately remains a separate statement.
            SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            -- This comment and the final SELECT must survive reinsertion.
            SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('new', 'new');
            $body$;
            """);

        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));
        Assert.Equal(2, plan.Changes.Count);
        Assert.Equal(new[] { 1, 2 }, plan.Changes.Select(change => change.Number));
        Assert.Contains("-- First SELECT deliberately remains a separate statement.", plan.ReplacementDefinition);
        Assert.Contains("-- This comment and the final SELECT must survive reinsertion.", plan.ReplacementDefinition);
        Assert.All(plan.Changes, change => Assert.Contains("p_customer", change.SuggestedSql));
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void PlpgsqlIfLoopAndSelectIntoKeepControlFlowAndVariableBindings()
    {
        const string definition = """
            CREATE FUNCTION routine_lab.total(p_customer integer, p_enabled boolean) RETURNS numeric LANGUAGE plpgsql STABLE AS $body$
            DECLARE v_order record; v_amount numeric; v_total numeric := 0;
            BEGIN
                -- Untouched control flow, locals and output.
                IF NOT p_enabled THEN RETURN v_total; END IF;
                FOR v_order IN
                    SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid')
                LOOP
                    SELECT coalesce(sum(i.amount), 0) INTO STRICT v_amount FROM routine_lab.items i
                    WHERE i.order_id = v_order.id AND i.status IN ('paid', 'paid');
                    v_total := v_total + v_amount;
                END LOOP;
                RETURN v_total;
            END;
            $body$;
            """;
        var plan = Prepare("total", "f", definition);

        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));
        Assert.Equal("plpgsql", plan.Language);
        Assert.Equal(2, plan.Parameters.Count);
        Assert.Equal(2, plan.Changes.Count);
        Assert.Contains(plan.Changes, change => change.Context == "Ciklus lekérdezése");
        Assert.Contains(plan.Changes, change => change.Context == "Változóba olvasott lekérdezés");
        Assert.Contains("-- Untouched control flow, locals and output.", plan.ReplacementDefinition);
        Assert.Contains("IF NOT p_enabled THEN RETURN v_total; END IF;", plan.ReplacementDefinition);
        Assert.Contains("INTO STRICT v_amount", plan.ReplacementDefinition);
        Assert.Contains("v_total := v_total + v_amount;", plan.ReplacementDefinition);
        Assert.Contains("p_customer", plan.Changes[0].SuggestedSql);
        Assert.Contains("v_order.id", plan.Changes[1].SuggestedSql);
        Assert.All(plan.Changes, change => Assert.DoesNotContain("$100000", change.SuggestedSql));
        Assert.DoesNotContain("$100000", plan.ReplacementDefinition);
        Assert.DoesNotContain("'paid', 'paid'", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void TamperedWholeRoutineReplacementCannotPassUpdateValidation()
    {
        var plan = Prepare("read_ids", "f", """
            CREATE FUNCTION routine_lab.read_ids(p_customer integer) RETURNS SETOF integer LANGUAGE plpgsql STABLE AS $body$
            BEGIN
                RETURN QUERY SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);
        Assert.True(plan.HasChanges, string.Join(" ", plan.Notices));
        string tampered = plan.ReplacementDefinition.Replace("SELECT o.id", "SELECT o.id + 100", StringComparison.Ordinal);
        Assert.NotEqual(plan.ReplacementDefinition, tampered);

        Assert.Throws<InvalidOperationException>(() => RoutineOptimizationPlanner.ValidateUpdate(plan.Update with { ReplacementDefinition = tampered }));
    }

    [Fact]
    public async Task SameSourceAndTestDatabaseIsRejectedBeforeConnecting()
    {
        var service = new RoutineOptimizationService();
        var plan = Prepare("read_ids", "f", """
            CREATE FUNCTION routine_lab.read_ids(p_customer integer) RETURNS SETOF integer LANGUAGE sql STABLE AS $body$
            SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            $body$;
            """);
        var source = new DatabaseConnectionOptions { Host = "unreachable.invalid", Database = "same_database", Username = "source_user" };
        var target = source.Copy();
        target.Username = "other_user";

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.TestAsync(plan,
            [new("One case", ["1"])], 3, source, "unused", target, "unused"));

        Assert.Contains("különálló tesztadatbázist", exception.Message);
    }

    [PostgreSqlMetadataFact]
    public async Task WholeFunctionTestAndApplyPreserveBodyHeaderAndConsumeSuccessfulReportOnce()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));

        var report = await service.TestAsync(plan, [new("Paid rows", ["1", "true"]), new("All rows", ["1", "false"])],
            3, f.SourceOptions, f.SourcePassword, f.TestOptions, f.TestPassword);

        Assert.True(report.CanApply, Describe(report));
        Assert.Equal(f.OriginalDefinition, await f.SourceDefinition());
        Assert.Equal(f.OriginalDefinition, await f.TestDefinition());
        Assert.Equal(f.SourceBaseline, await f.SourceRows());
        Assert.Equal(f.TestBaseline, await f.TestRows());

        await service.ApplyAsync(plan, report, f.SourceOptions, f.SourcePassword);

        string applied = await f.SourceDefinition();
        Assert.True(RoutineOptimizationPlanner.DefinitionsMatch(applied, plan.ReplacementDefinition));
        Assert.Contains("-- Keep this comment and both branches.", applied);
        Assert.Contains("IF p_paid THEN", applied);
        Assert.Contains("RAISE EXCEPTION 'Invalid customer'", applied);
        Assert.Contains("RETURNS TABLE(order_id integer, amount numeric)", applied);
        Assert.Contains("STABLE", applied);
        Assert.DoesNotContain("'paid', 'paid'", applied);
        Assert.Equal(f.OriginalDefinition, await f.TestDefinition());
        Assert.Equal(f.SourceBaseline, await f.SourceRows());
        Assert.Equal(f.TestBaseline, await f.TestRows());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report, f.SourceOptions, f.SourcePassword));
        Assert.Equal(applied, await f.SourceDefinition());
    }

    [PostgreSqlMetadataFact]
    public async Task ChangedSourceDefinitionBlocksTestingAndCannotBeOverwritten()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        string changed = f.OriginalDefinition.Replace("-- Keep this comment and both branches.", "-- Someone edited this routine.", StringComparison.Ordinal);
        await f.ExecuteSource(changed);
        string current = await f.SourceDefinition();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.TestAsync(plan, [new("Paid rows", ["1", "true"])],
            3, f.SourceOptions, f.SourcePassword, f.TestOptions, f.TestPassword));

        Assert.Contains("megváltozott", exception.Message);
        Assert.Equal(current, await f.SourceDefinition());
        Assert.Equal(f.OriginalDefinition, await f.TestDefinition());
    }

    [PostgreSqlMetadataFact]
    public async Task ChangedSourceAfterSuccessfulTestBlocksApply()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        var report = await service.TestAsync(plan, [new("Paid rows", ["1", "true"])], 3,
            f.SourceOptions, f.SourcePassword, f.TestOptions, f.TestPassword);
        Assert.True(report.CanApply, Describe(report));
        await f.ExecuteSource(f.OriginalDefinition.Replace("-- Keep this comment and both branches.", "-- Edited after test.", StringComparison.Ordinal));
        string current = await f.SourceDefinition();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report, f.SourceOptions, f.SourcePassword));

        Assert.Contains("megváltozott", exception.Message);
        Assert.Equal(current, await f.SourceDefinition());
    }

    private static RoutineOptimizationPlan Prepare(string name, string kind, string definition) =>
        new RoutineOptimizationPlanner().Prepare(new(new(42, "routine_lab", name, kind, ""), definition));
    private static string Describe(RoutineTestReport report) => report.Message + " " + string.Join(" | ", report.Cases.Select(result => result.Name + ": " + result.Message));

    private sealed class PipelineFixture(NpgsqlConnection source, NpgsqlConnection target, DatabaseConnectionOptions sourceOptions,
        DatabaseConnectionOptions testOptions, string sourcePassword, string testPassword, string schema, string? ownedTestDatabase) : IAsyncDisposable
    {
        public DatabaseConnectionOptions SourceOptions => sourceOptions;
        public DatabaseConnectionOptions TestOptions => testOptions;
        public string SourcePassword => sourcePassword;
        public string TestPassword => testPassword;
        public DatabaseRoutine Routine { get; private set; } = null!;
        public string OriginalDefinition { get; private set; } = "";
        public string SourceBaseline { get; private set; } = "";
        public string TestBaseline { get; private set; } = "";
        public Task ExecuteSource(string sql) => Execute(source, sql);
        public Task<string> SourceDefinition() => Definition(source);
        public Task<string> TestDefinition() => Definition(target);
        public Task<string> SourceRows() => Rows(source);
        public Task<string> TestRows() => Rows(target);

        private static async Task Execute(NpgsqlConnection connection, string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
        private async Task<string> Definition(NpgsqlConnection connection)
        {
            await using var command = new NpgsqlCommand("SELECT pg_catalog.pg_get_functiondef(p.oid) FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = @schema AND p.proname = 'report'", connection);
            command.Parameters.AddWithValue("schema", schema);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        private async Task<string> Rows(NpgsqlConnection connection)
        {
            await using var command = new NpgsqlCommand($"SELECT jsonb_agg(to_jsonb(o) ORDER BY o.id)::text FROM {schema}.orders o", connection);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        public static async Task<PipelineFixture> Create()
        {
            var sourceBuilder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!) { Pooling = false };
            string? configuredTarget = Environment.GetEnvironmentVariable("SQLPLAN_ROUTINE_TEST_CONNECTION");
            string? ownedTestDatabase = string.IsNullOrWhiteSpace(configuredTarget) ? "routine_pipeline_" + Guid.NewGuid().ToString("N") : null;
            var targetBuilder = new NpgsqlConnectionStringBuilder(string.IsNullOrWhiteSpace(configuredTarget) ? sourceBuilder.ConnectionString : configuredTarget) { Pooling = false };
            if (ownedTestDatabase is not null) targetBuilder.Database = ownedTestDatabase;
            string schema = "routine_pipe_" + Guid.NewGuid().ToString("N");
            var source = new NpgsqlConnection(sourceBuilder.ConnectionString);
            var target = new NpgsqlConnection(targetBuilder.ConnectionString);
            await source.OpenAsync();
            var fixture = new PipelineFixture(source, target, Options(sourceBuilder, schema), Options(targetBuilder, schema),
                sourceBuilder.Password ?? "", targetBuilder.Password ?? "", schema, ownedTestDatabase);
            try
            {
                if (ownedTestDatabase is not null) await Execute(source, $"CREATE DATABASE {ownedTestDatabase}");
                await target.OpenAsync();
                string setup = $$"""
                    CREATE SCHEMA {{schema}};
                    CREATE TABLE {{schema}}.orders(id integer PRIMARY KEY, customer_id integer, amount numeric, status text);
                    INSERT INTO {{schema}}.orders VALUES (1, 1, 10, 'paid'), (2, 1, 7, 'new'), (3, 2, 8, 'paid');
                    CREATE FUNCTION {{schema}}.report(p_customer integer, p_paid boolean)
                    RETURNS TABLE(order_id integer, amount numeric) LANGUAGE plpgsql STABLE AS $body$
                    BEGIN
                        -- Keep this comment and both branches.
                        IF p_customer < 0 THEN RAISE EXCEPTION 'Invalid customer'; END IF;
                        IF p_paid THEN
                            RETURN QUERY SELECT o.id, o.amount FROM {{schema}}.orders o
                            WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid') ORDER BY o.id;
                        ELSE
                            RETURN QUERY SELECT o.id, o.amount FROM {{schema}}.orders o
                            WHERE o.customer_id = p_customer ORDER BY o.id;
                        END IF;
                    END;
                    $body$;
                    """;
                await Execute(source, setup);
                await Execute(target, setup);
                fixture.Routine = Assert.Single((await new PostgreSqlRoutineCatalogService().SearchAsync(fixture.SourceOptions, fixture.SourcePassword, "report", schema))
                    .Where(routine => routine.Name == "report"));
                fixture.OriginalDefinition = await fixture.SourceDefinition();
                fixture.SourceBaseline = await fixture.SourceRows();
                fixture.TestBaseline = await fixture.TestRows();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }
        private static DatabaseConnectionOptions Options(NpgsqlConnectionStringBuilder builder, string schema) => new()
        {
            Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable
        };
        public async ValueTask DisposeAsync()
        {
            try
            {
                if (target.State == System.Data.ConnectionState.Open) await Execute(target, $"DROP SCHEMA IF EXISTS {schema} CASCADE");
            }
            finally
            {
                await target.DisposeAsync();
                try
                {
                    await Execute(source, $"DROP SCHEMA IF EXISTS {schema} CASCADE");
                    if (ownedTestDatabase is not null) await Execute(source, $"DROP DATABASE IF EXISTS {ownedTestDatabase} WITH (FORCE)");
                }
                finally { await source.DisposeAsync(); }
            }
        }
    }
}
