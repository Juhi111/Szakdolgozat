using Npgsql;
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
    public async Task LiveCatalogSearchHandlesOverloadsLiteralInputAndDefinitionsWithoutExecutingRoutines()
    {
        string connectionString = Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!;
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var options = new DatabaseConnectionOptions
        {
            Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, TlsMode = DatabaseTlsMode.Disable
        };
        string schema = "routine_test_" + Guid.NewGuid().ToString("N");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        async Task Execute(string sql) { await using var command = new NpgsqlCommand(sql, connection); await command.ExecuteNonQueryAsync(); }
        try
        {
            await Execute($"""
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
            await Execute($"DROP FUNCTION {schema}.probe(integer)");
            Assert.Null(await service.GetDefinitionAsync(options, password, integer));
        }
        finally { await Execute($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
    }
}
