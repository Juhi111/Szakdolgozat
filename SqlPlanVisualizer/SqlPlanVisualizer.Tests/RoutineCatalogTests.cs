using Npgsql;
using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineCatalogTests
{
    [Fact]
    public async Task CancelledSearchDoesNotOpenConnection()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgreSqlRoutineCatalogService()
            .SearchAsync(new(), "", "", "", cancellation.Token));
    }

    [PostgreSqlMetadataFact]
    public async Task DemoScriptIsRepeatableAndEveryRoutineCanBeCalled()
    {
        string connectionString = Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!;
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var options = new DatabaseConnectionOptions
        {
            Host = builder.Host!,
            Port = builder.Port,
            Database = builder.Database!,
            Username = builder.Username!,
            TlsMode = DatabaseTlsMode.Disable
        };
        string schema = "routine_demo_test_" + Guid.NewGuid().ToString("N");
        string sql = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "routine-demo.sql")))
            .Replace("spv_routine_demo", schema);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        async Task<object?> Scalar(string text) { await using var command = new NpgsqlCommand(text, connection); return await command.ExecuteScalarAsync(); }
        try
        {
            await connection.ExecuteTestSqlAsync(sql);
            await connection.ExecuteTestSqlAsync(sql);
            Assert.Equal(100L, await Scalar($"SELECT count(*) FROM {schema}.customers"));
            Assert.Equal(5000L, await Scalar($"SELECT count(*) FROM {schema}.orders"));
            var service = new PostgreSqlRoutineCatalogService();
            var routines = await service.SearchAsync(options, builder.Password ?? "", "", schema);
            Assert.Equal(5, routines.Count);
            Assert.Equal(4, routines.Count(r => r.Kind == "f"));
            Assert.Single(routines.Where(r => r.Kind == "p"));
            Assert.Equal(2, routines.Count(r => r.Name == "customer_orders"));
            foreach (var routine in routines)
            {
                string? definition = await service.GetDefinitionAsync(options, builder.Password ?? "", routine);
                Assert.NotNull(definition);
                if (routine.Name is not ("customer_orders" or "yearly_summary")) continue;
                var plan = new RoutineOptimizationPlanner().Prepare(new(routine, definition!));
                var values = plan.Parameters.Select(p => p.Name switch
                {
                    "p_customer_id" => "42",
                    "p_from_date" => "'2025-01-01'",
                    "p_year" => "2024",
                    _ => throw new InvalidOperationException()
                }).ToArray();
                // Az át nem írandó mintarutinokat is az aktív SELECT-kötővel ellenőrizzük.
                var function = Parser.Parse(definition!).Value!.Stmts[0].Stmt.CreateFunctionStmt;
                string body = function.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval;
                var fragment = new PlpgsqlSelectFragment(1, 0, body.Length, body, body, RoutineQueryContext.Sql, null,
                    plan.Parameters.Select(p => new PlpgsqlVariable(p.Name, p.SqlType)).ToArray(), new HashSet<string> { routine.Name });
                var (symbolicSql, bindings) = fragment.PrepareWithParameters(plan.Parameters, routine.Name);
                string prepared = RoutineSelectPreparation.Bind(symbolicSql,
                    bindings, RoutineSelectPreparation.ReadValues(plan.Parameters, values)).TrimEnd().TrimEnd(';');
                string call = $"SELECT * FROM {schema}.{routine.Name}({string.Join(", ", values)})";
                Assert.Equal(false, await Scalar($"SELECT EXISTS (({call}) EXCEPT ALL ({prepared}))"));
                Assert.Equal(false, await Scalar($"SELECT EXISTS (({prepared}) EXCEPT ALL ({call}))"));
            }
            Assert.Equal(50L, await Scalar($"SELECT count(*) FROM {schema}.customer_orders(42)"));
            long recent = (long)(await Scalar($"SELECT count(*) FROM {schema}.customer_orders(42, DATE '2025-01-01')"))!;
            Assert.InRange(recent, 1, 49);
            Assert.Equal(await Scalar($"SELECT sum(amount) FROM {schema}.orders WHERE customer_id = 42 AND status = 'paid'"),
                await Scalar($"SELECT {schema}.customer_total(42)"));
            Assert.Equal(0m, await Scalar($"SELECT {schema}.customer_total(999)"));
            Assert.True((long)(await Scalar($"SELECT count(*) FROM {schema}.yearly_summary(2024)"))! > 0);
            Assert.Equal(0L, await Scalar($"SELECT count(*) FROM {schema}.yearly_summary(1999)"));
            await using var report = new NpgsqlCommand($"CALL {schema}.customer_report(42, 0::bigint, 0::numeric)", connection);
            await using (var reader = await report.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal(50, reader.GetInt64(0));
                Assert.True(reader.GetDecimal(1) > 0);
            }
            Assert.Equal(5000L, await Scalar($"SELECT count(*) FROM {schema}.orders"));
        }
        finally
        {
            await connection.ExecuteTestSqlAsync("ROLLBACK");
            await connection.ExecuteTestSqlAsync($"DROP SCHEMA IF EXISTS {schema} CASCADE");
        }
    }

    [PostgreSqlMetadataFact]
    public async Task LiveCatalogSearchHandlesOverloadsLiteralInputAndDefinitionsWithoutExecutingRoutines()
    {
        string connectionString = Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!;
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var options = new DatabaseConnectionOptions
        {
            Host = builder.Host!,
            Port = builder.Port,
            Database = builder.Database!,
            Username = builder.Username!,
            TlsMode = DatabaseTlsMode.Disable
        };
        string schema = "routine_test_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        try
        {
            await connection.ExecuteTestSqlAsync($"""
                CREATE SCHEMA {schema};
                CREATE FUNCTION {schema}.probe(x integer) RETURNS integer LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'must not execute'; END $$;
                CREATE FUNCTION {schema}.probe(x text) RETURNS text LANGUAGE sql AS $$ SELECT x $$;
                CREATE PROCEDURE {schema}.probe_action() LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'must not execute'; END $$;
                CREATE FUNCTION {schema}."find_%'"() RETURNS integer LANGUAGE sql AS $$ SELECT 1 $$;
                """);
            var service = new PostgreSqlRoutineCatalogService();
            string password = builder.Password ?? "";
            var all = await service.SearchAsync(options, password, "", schema);
            Assert.Equal(4, all.Count);
            var overloads = await service.SearchAsync(options, password, "PROBE", schema);
            Assert.Equal(3, overloads.Count);
            Assert.Equal(2, overloads.Count(r => r.Name == "probe"));
            Assert.Equal(3, overloads.Select(r => r.Oid).Distinct().Count());
            Assert.Single(await service.SearchAsync(options, password, "_%'", schema));
            Assert.Empty(await service.SearchAsync(options, password, "x' OR true --", schema));
            Assert.Empty(await service.SearchAsync(options, password, "", schema + "' OR true --"));
            foreach (var routine in all)
            {
                string? definition = await service.GetDefinitionAsync(options, password, routine);
                Assert.Contains(routine.Kind == "p" ? "CREATE OR REPLACE PROCEDURE" : "CREATE OR REPLACE FUNCTION", definition);
            }
            var integer = overloads.Single(r => r.Name == "probe" && r.Arguments.Contains("integer"));
            Assert.Null(await service.GetDefinitionAsync(options, password, integer with { Name = "renamed" }));
            await connection.ExecuteTestSqlAsync($"DROP FUNCTION {schema}.probe(integer)");
            Assert.Null(await service.GetDefinitionAsync(options, password, integer));
        }
        finally { await connection.ExecuteTestSqlAsync($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
    }
}
