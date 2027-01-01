using Npgsql;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineCatalogUpdateTests
{
    [PostgreSqlMetadataFact]
    public async Task CompositeTypesKeepCanonicalDefinitionsAndSaveUsesTheSelectedSchema()
    {
        await using var fixture = await Fixture.Create();
        await fixture.Execute($"""
            SET search_path = {fixture.Schema};
            CREATE FUNCTION {fixture.Schema}.composite_orders() RETURNS SETOF {fixture.Schema}.spv_demo_orders
            LANGUAGE sql AS $$ SELECT o.* FROM spv_demo_orders o WHERE o.id IN (1, 1) $$;
            CREATE FUNCTION {fixture.Schema}.composite_echo(p {fixture.Schema}.spv_demo_orders) RETURNS {fixture.Schema}.spv_demo_orders
            LANGUAGE sql AS $$ SELECT p $$;
            """);
        var catalog = new PostgreSqlRoutineCatalogService();
        var routines = await catalog.SearchAsync(fixture.Options, fixture.Password, "composite_", fixture.Schema);
        Assert.Equal(2, routines.Count);
        foreach (var routine in routines)
        {
            string definition = (await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, routine))!;
            Assert.Contains(fixture.Schema + ".spv_demo_orders", definition);
            await fixture.Execute($"SET search_path = {fixture.Schema}");
            Assert.Equal(definition, await fixture.ReadDefinition(routine));
        }
        var echo = routines.Single(r => r.Name == "composite_echo");
        Assert.Contains(fixture.Schema + ".spv_demo_orders", echo.Arguments);
        Assert.Null(await fixture.ReadDefinition(echo with { Arguments = "p integer" }));

        var selected = routines.Single(r => r.Name == "composite_orders");
        string original = (await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, selected))!;
        var plan = new RoutineOptimizationPlanner().Prepare(new(selected, original));
        Assert.True(plan.HasChanges);
        Assert.True(plan.CanTest, plan.TestBlockReason);
        string call = $"{fixture.Schema}.{selected.Name}()";
        await fixture.Execute($"SET search_path = {fixture.Schema}");
        object? before = await fixture.Rows(call);
        Assert.NotEqual(DBNull.Value, before);
        var updater = new PostgreSqlRoutineUpdateService();
        await updater.ApplyAsync(fixture.Options, fixture.Password, plan.Update);
        string updated = (await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, selected))!;
        Assert.True(RoutineOptimizationPlanner.DefinitionsMatch(updated, plan.ReplacementDefinition));
        Assert.Equal(before, await fixture.Rows(call));
        await Assert.ThrowsAsync<InvalidOperationException>(() => updater.ApplyAsync(fixture.Options, fixture.Password, plan.Update));
    }

    [PostgreSqlMetadataFact]
    public async Task MeasuredFunctionsAndSqlProcedureCanBeReplacedByTheirOwnerWithoutSpecializingParameters()
    {
        await using var fixture = await Fixture.Create();
        string role = "routine_owner_" + Guid.NewGuid().ToString("N");
        try
        {
            await fixture.Execute($"CREATE ROLE {role} LOGIN PASSWORD 'test-only-password'; GRANT USAGE, CREATE ON SCHEMA {fixture.Schema} TO {role}; GRANT SELECT ON ALL TABLES IN SCHEMA {fixture.Schema} TO {role}");
            var ownerOptions = fixture.Options.Copy();
            ownerOptions.Username = role;
            var catalog = new PostgreSqlRoutineCatalogService();
            var routines = await catalog.SearchAsync(fixture.Options, fixture.Password, "spv_demo_", fixture.Schema);
            Assert.Equal(5, routines.Count);
            foreach (var routine in routines)
            {
                string original = (await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, routine))!;
                string[] values = routine.Name == "spv_demo_daily_orders" ? ["'2024-06-15'"]
                    : routine.Name is "spv_demo_customer_orders" or "spv_demo_procedure" ? ["42"] : [];
                var workflow = new RoutineOptimizationService();
                var plan = workflow.Prepare(new(routine, original));
                Assert.True(plan.CanTest, plan.TestBlockReason);
                var report = await workflow.TestAsync(plan, [new("Próba", values)], 5, fixture.Options, fixture.Password);
                Assert.True(report.CanApply, report.Message + " " + string.Join(" ", report.Cases.Select(result => result.Message)));
                Assert.All(report.Cases, result =>
                {
                    Assert.Equal(ResultCheckStatus.MatchingRows, result.ResultCheck.Status);
                    Assert.False(result.ResultCheck.BothEmpty);
                });
                string kind = routine.Kind == "p" ? "PROCEDURE" : "FUNCTION";
                var updater = new PostgreSqlRoutineUpdateService();
                var denied = await Assert.ThrowsAsync<PostgresException>(() => updater.ApplyAsync(ownerOptions, "test-only-password", plan.Update));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
                Assert.Equal(original, await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, routine));
                await fixture.Execute($"ALTER {kind} {routine.Signature} OWNER TO {role}");
                // Más paraméterértékekkel is ugyanaz maradjon a rutin eredménye, ne csak a mért 42-vel.
                string[] calls = routine.Kind == "p" ? [] : routine.Name switch
                {
                    "spv_demo_customer_orders" => [$"{fixture.Schema}.{routine.Name}(7)", $"{fixture.Schema}.{routine.Name}(42)"],
                    "spv_demo_daily_orders" => [$"{fixture.Schema}.{routine.Name}(DATE '2024-06-15')", $"{fixture.Schema}.{routine.Name}(DATE '2025-01-01')"],
                    _ => [$"{fixture.Schema}.{routine.Name}()"]
                };
                var before = new List<object?>();
                foreach (string call in calls) before.Add(await fixture.Rows(call));
                await updater.ApplyAsync(ownerOptions, "test-only-password", plan.Update);
                string updated = (await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, routine))!;
                Assert.NotEqual(original, updated);
                Assert.True(RoutineOptimizationPlanner.DefinitionsMatch(updated, plan.ReplacementDefinition));
                for (int i = 0; i < calls.Length; i++) Assert.Equal(before[i], await fixture.Rows(calls[i]));
                if (routine.Kind == "p") await fixture.Execute($"CALL {fixture.Schema}.{routine.Name}(7)");
                await Assert.ThrowsAsync<InvalidOperationException>(() => updater.ApplyAsync(ownerOptions, "test-only-password", plan.Update));
            }
        }
        finally
        {
            await fixture.Execute($"DROP SCHEMA {fixture.Schema} CASCADE");
            await fixture.Execute($"DROP ROLE IF EXISTS {role}");
        }
    }

    [PostgreSqlMetadataFact]
    public async Task FailedDdlAndCancellationRollBackAndStaleOrRecreatedRoutinesAreRejected()
    {
        await using var fixture = await Fixture.Create();
        var catalog = new PostgreSqlRoutineCatalogService();
        var routine = Assert.Single(await catalog.SearchAsync(fixture.Options, fixture.Password, "spv_demo_customer_orders", fixture.Schema));
        string original = (await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, routine))!;
        var plan = new RoutineOptimizationPlanner().Prepare(new(routine, original));
        Assert.True(plan.HasChanges);
        var updater = new PostgreSqlRoutineUpdateService();
        string trigger = "reject_routine_" + Guid.NewGuid().ToString("N");
        try
        {
            await fixture.Execute($"""
                CREATE FUNCTION {fixture.Schema}.reject_update() RETURNS event_trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_event_trigger_ddl_commands() WHERE objid = {routine.Oid} AND classid = 'pg_proc'::regclass) THEN
                        RAISE EXCEPTION 'test: reject after routine DDL';
                    END IF;
                END $$;
                CREATE EVENT TRIGGER {trigger} ON ddl_command_end WHEN TAG IN ('CREATE FUNCTION') EXECUTE FUNCTION {fixture.Schema}.reject_update();
                """);
            var failure = await Assert.ThrowsAsync<PostgresException>(() => updater.ApplyAsync(fixture.Options, fixture.Password, plan.Update));
            Assert.Contains("test: reject", failure.MessageText);
            Assert.Equal(original, await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, routine));
        }
        finally { await fixture.Execute($"DROP EVENT TRIGGER IF EXISTS {trigger}"); }

        await fixture.Execute($"SELECT pg_advisory_lock(1936747569, {unchecked((int)routine.Oid)})");
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => updater.ApplyAsync(fixture.Options, fixture.Password, plan.Update, cancel.Token));
            Assert.Equal(original, await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, routine));
        }
        finally { await fixture.Execute($"SELECT pg_advisory_unlock(1936747569, {unchecked((int)routine.Oid)})"); }

        await fixture.Execute(original.Replace("o.amount + 20", "o.amount + 30"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => updater.ApplyAsync(fixture.Options, fixture.Password, plan.Update));
        Assert.Contains("o.amount + 30", await catalog.GetDefinitionAsync(fixture.Options, fixture.Password, routine));
        await fixture.Execute($"DROP FUNCTION {routine.Signature}; {original}");
        await Assert.ThrowsAsync<InvalidOperationException>(() => updater.ApplyAsync(fixture.Options, fixture.Password, plan.Update));
    }

    private sealed class Fixture(NpgsqlConnection connection, DatabaseConnectionOptions options, string password, string schema) : IAsyncDisposable
    {
        public DatabaseConnectionOptions Options => options;
        public string Password => password;
        public string Schema => schema;
        public Task Execute(string sql) => connection.ExecuteTestSqlAsync(sql);
        public Task<string?> ReadDefinition(DatabaseRoutine routine) =>
            PostgreSqlRoutineCatalogService.ReadDefinitionAsync(connection, null, routine, CancellationToken.None);
        public async Task<object?> Rows(string call)
        {
            await using var command = new NpgsqlCommand($"SELECT jsonb_agg(to_jsonb(t) ORDER BY to_jsonb(t)::text)::text FROM {call} AS t", connection);
            return await command.ExecuteScalarAsync();
        }
        public static async Task<Fixture> Create()
        {
            var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
            string schema = "routine_update_test_" + Guid.NewGuid().ToString("N");
            var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            var options = new DatabaseConnectionOptions { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
            var fixture = new Fixture(connection, options, builder.Password ?? "", schema);
            try
            {
                string script = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "szakdoga-lab-routines.sql"))).Replace("szakdoga_lab", schema);
                await fixture.Execute(script);
                await fixture.Execute($"CREATE PROCEDURE {schema}.spv_demo_procedure(p_id integer) LANGUAGE sql AS $$ SELECT o.id FROM {schema}.spv_demo_orders o WHERE o.customer_id = p_id AND o.status IN ('paid', 'paid', 'new') $$");
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync()
        {
            try { await Execute("ROLLBACK"); await Execute($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
            finally { await connection.DisposeAsync(); }
        }
    }
}
