using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class MetadataRewritePreparationTests
{
    [Fact]
    public async Task SqlPreparationLoadsTheOriginalUnqualifiedReferenceAndEnablesRelationalRewrite()
    {
        const string sql = "SELECT DISTINCT c.id FROM customers c";
        var metadata = new Metadata();
        var preparation = new MetadataRewritePreparationService(metadata);
        var statement = Assert.Single(new PostgreSqlQueryService().ParseSummary(sql).Statements);
        var result = await preparation.SuggestAsync(sql, statement, Options(), "");
        var suggestion = Assert.Single(result.Suggestions.Where(s => !s.IsAlternative));
        Assert.Equal("REDUNDANT_DISTINCT_REWRITE", suggestion.RuleId);
        Assert.Contains("lab.customers", suggestion.SuggestedSql);
        Assert.Contains(new DatabaseTableReference(null, "customers"), metadata.Requests);
        Assert.Empty(result.Notices);
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("plpgsql")]
    public async Task QualifiedRoutineUsesMetadataPreparation(string language)
    {
        var metadata = new Metadata();
        var service = new RoutineOptimizationService(preparation: new(metadata));
        var source = Source("SELECT DISTINCT c.id FROM lab.customers c", language);
        Assert.False(service.Prepare(source).HasChanges);
        var single = await service.PrepareAsync(source, Options(), "");
        Assert.True(single.HasChanges);
        Assert.True(single.Update.RequiresRelationalMetadata);
        Assert.Equal("REDUNDANT_DISTINCT_REWRITE", Assert.Single(single.Changes).Suggestion.RuleId);
    }

    [Fact]
    public async Task MetadataLookupPrecedesFallbackRewriting()
    {
        var metadata = new Metadata { Table = null };
        var rule = new ObservingRule(() => Assert.NotEmpty(metadata.Requests));
        var planner = new RoutineOptimizationPlanner(new SqlRewriteService([rule]));
        var preparation = new MetadataRewritePreparationService(metadata);

        var plan = await preparation.PrepareRoutineAsync(
            Source("SELECT c.id FROM lab.customers c"), planner, Options(), "");

        Assert.Equal(1, rule.Calls);
        Assert.False(plan.HasChanges);
        Assert.Equal(new DatabaseTableReference("lab", "customers"), Assert.Single(metadata.Requests));
    }

    [Theory]
    [InlineData("sql", false)]
    [InlineData("sql", true)]
    [InlineData("plpgsql", false)]
    [InlineData("plpgsql", true)]
    public async Task UnavailableMetadataRetainsSyntaxRewrites(string language, bool timeout)
    {
        var metadata = new Metadata { Table = null, ThrowTimeout = timeout };
        var service = new RoutineOptimizationService(preparation: new(metadata));
        var source = Source("SELECT DISTINCT c.id FROM lab.customers c WHERE c.id IN (1)", language);

        var plan = await service.PrepareAsync(source, Options(), "");

        var change = Assert.Single(plan.Changes);
        Assert.Equal("SINGLETON_IN_REWRITE", change.Suggestion.RuleId);
        Assert.Contains("SELECT DISTINCT", plan.ReplacementDefinition);
        Assert.Contains("c.id = 1", plan.ReplacementDefinition);
        Assert.False(plan.Update.RequiresRelationalMetadata);
        Assert.NotEmpty(plan.Notices);
        Assert.Single(metadata.Requests);
    }

    [Theory]
    [InlineData("not SQL")]
    [InlineData("CREATE FUNCTION lab.report() RETURNS integer LANGUAGE plpython3u AS $$ return 1 $$")]
    [InlineData("CREATE FUNCTION lab.report() RETURNS SETOF bigint LANGUAGE sql SECURITY DEFINER AS $$ SELECT c.id FROM lab.customers c WHERE c.id IN (1) $$")]
    public async Task UnsupportedRoutineDoesNotLoadMetadata(string definition)
    {
        var metadata = new Metadata();
        var service = new RoutineOptimizationService(preparation: new(metadata));
        var source = Source("") with { Definition = definition };

        var plan = await service.PrepareAsync(source, Options(), "");

        Assert.False(plan.HasChanges);
        Assert.False(plan.CanTest);
        Assert.Equal(definition, plan.ReplacementDefinition);
        Assert.NotEmpty(plan.Notices);
        Assert.Empty(metadata.Requests);
    }

    [Fact]
    public async Task UnqualifiedRoutineRetainsCallerSearchPathAndExistingSyntaxRewrites()
    {
        var metadata = new Metadata();
        var service = new RoutineOptimizationService(preparation: new(metadata));
        var source = Source("SELECT DISTINCT c.id FROM customers c WHERE c.id IN (1)");
        var plan = await service.PrepareAsync(source, Options(), "");
        Assert.True(plan.HasChanges);
        Assert.Contains("SELECT DISTINCT", plan.ReplacementDefinition);
        Assert.DoesNotContain("lab.customers", plan.ReplacementDefinition);
        Assert.False(plan.Update.RequiresRelationalMetadata);
        Assert.Contains(plan.Notices, message => message.Contains("keresési útvonal"));
        Assert.Empty(metadata.Requests);
    }

    [Fact]
    public async Task MixedRoutineLoadsOnlyQualifiedPhysicalTablesOnce()
    {
        var metadata = new Metadata();
        var service = new RoutineOptimizationService(preparation: new(metadata));
        var source = Source("", "plpgsql") with
        {
            Definition = """
                CREATE FUNCTION lab.report() RETURNS SETOF bigint LANGUAGE plpgsql STABLE AS $$
                BEGIN
                    RETURN QUERY SELECT DISTINCT c.id FROM lab.customers c;
                    RETURN QUERY WITH sample AS (SELECT id FROM lab.customers)
                        SELECT id FROM sample WHERE id IN (1);
                    RETURN QUERY SELECT DISTINCT c.id FROM customers c WHERE c.id IN (1);
                END;
                $$
                """
        };

        var plan = await service.PrepareAsync(source, Options(), "");

        Assert.Equal(new DatabaseTableReference("lab", "customers"), Assert.Single(metadata.Requests));
        Assert.Contains(plan.Changes, change => change.Suggestion.RuleId == "REDUNDANT_DISTINCT_REWRITE");
        Assert.Contains(plan.Notices, message => message.Contains("keresési útvonal"));
        Assert.Contains("FROM customers", plan.ReplacementDefinition);
    }

    [Fact]
    public async Task ChangedKeysRejectTheOldPlanBeforeAnyRoutineReadOrMeasurement()
    {
        var metadata = new Metadata();
        var service = new RoutineOptimizationService(catalog: new NoCatalog(), preparation: new(metadata));
        var plan = await service.PrepareAsync(Source("SELECT DISTINCT c.id FROM lab.customers c"), Options(), "");
        Assert.True(plan.HasChanges);
        metadata.Table = RelationalRewriteTests.Table("customers", valid: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TestAsync(plan, [new("első", [])], 5, Options(), ""));
    }

    [Fact]
    public async Task CopiedTamperedPlanIsRegeneratedAndRejected()
    {
        var service = new RoutineOptimizationService(catalog: new NoCatalog(), preparation: new(new Metadata()));
        var plan = await service.PrepareAsync(Source("SELECT DISTINCT c.id FROM lab.customers c"), Options(), "");
        var tampered = plan with { ReplacementDefinition = plan.ReplacementDefinition.Replace("SELECT c.id", "SELECT c.id + 1") };
        Assert.NotEqual(plan.ReplacementDefinition, tampered.ReplacementDefinition);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.TestAsync(tampered, [new("első", [])], 5, Options(), ""));
    }

    [PostgreSqlMetadataFact]
    public async Task LiveQualifiedRoutineMetadataRewriteIsMeasuredAndRevalidatedBeforeSaving()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!);
        string schema = "metadata_pipeline_" + Guid.NewGuid().ToString("N");
        var options = new DatabaseConnectionOptions { Host = builder.Host!, Port = builder.Port, Database = builder.Database!, Username = builder.Username!, Schema = schema, TlsMode = DatabaseTlsMode.Disable };
        string password = builder.Password ?? "";
        await using var connection = new NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync();
        try
        {
            await connection.ExecuteTestSqlAsync($"""
                CREATE SCHEMA {schema};
                CREATE TABLE {schema}.customers(id bigint PRIMARY KEY);
                INSERT INTO {schema}.customers VALUES (1), (2);
                CREATE FUNCTION {schema}.report() RETURNS SETOF bigint LANGUAGE sql STABLE AS $$
                    SELECT DISTINCT c.id FROM {schema}.customers c
                $$;
                """);
            var catalog = new PostgreSqlRoutineCatalogService();
            var routine = Assert.Single(await catalog.SearchAsync(options, password, "report", schema));
            string definition = (await catalog.GetDefinitionAsync(options, password, routine))!;
            var service = new RoutineOptimizationService(preparation: new(new PostgreSqlIndexMetadataService()));
            var plan = await service.PrepareAsync(new(routine, definition), options, password);
            Assert.True(plan.Update.RequiresRelationalMetadata);
            var forged = plan.Update with { ReplacementDefinition = plan.ReplacementDefinition.Replace("SELECT c.id", "SELECT c.id + 1") };
            await Assert.ThrowsAsync<InvalidOperationException>(() => new PostgreSqlRoutineUpdateService().ApplyAsync(options, password, forged));
            Assert.Equal(definition, await catalog.GetDefinitionAsync(options, password, routine));
            var report = await service.TestAsync(plan with { }, [new("alapadat", [])], 5, options, password);
            Assert.True(report.CanApply, report.Message);
            Assert.Equal(ResultCheckStatus.MatchingRows, Assert.Single(report.Cases).ResultCheck.Status);
            await service.ApplyAsync(plan, report, options, password);
            string updated = (await catalog.GetDefinitionAsync(options, password, routine))!;
            Assert.True(RoutineOptimizationPlanner.DefinitionsMatch(updated, plan.ReplacementDefinition));
            Assert.DoesNotContain("DISTINCT", updated, StringComparison.OrdinalIgnoreCase);
        }
        finally { await connection.ExecuteTestSqlAsync($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
    }

    private static DatabaseConnectionOptions Options() => new() { Database = "test", Username = "reader", Schema = "lab" };
    private static RoutineSource Source(string sql, string language = "sql")
    {
        string body = language == "plpgsql" ? $"BEGIN RETURN QUERY {sql}; END;" : sql;
        return new(new(1, "lab", "report", "f", ""),
            $"CREATE FUNCTION lab.report() RETURNS SETOF bigint LANGUAGE {language} STABLE AS $$ {body} $$");
    }

    private sealed class Metadata : IDatabaseIndexMetadataService
    {
        public DatabaseTableMetadata? Table { get; set; } = RelationalRewriteTests.Table("customers");
        public bool ThrowTimeout { get; init; }
        public List<DatabaseTableReference> Requests { get; } = [];
        public Task<DatabaseTableMetadata?> GetTableAsync(DatabaseConnectionOptions options, string password, DatabaseTableReference table,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(table);
            if (ThrowTimeout) throw new TimeoutException("Tesztelt metaadat-időtúllépés.");
            return Task.FromResult(table.Table == Table?.Table ? Table : null);
        }
    }

    private sealed class ObservingRule(Action beforeRewrite) : ISqlRewriteRule
    {
        public int Calls { get; private set; }
        public IEnumerable<SqlRewriteSuggestion> Suggest(string sql)
        {
            beforeRewrite();
            Calls++;
            return [];
        }
    }

    private sealed class NoCatalog : IRoutineCatalogService
    {
        public Task<IReadOnlyList<DatabaseRoutine>> SearchAsync(DatabaseConnectionOptions options, string password, string name, string schema, CancellationToken token = default)
            => throw new Xunit.Sdk.XunitException("Nem indulhat katalóguslekérés.");
        public Task<string?> GetDefinitionAsync(DatabaseConnectionOptions options, string password, DatabaseRoutine routine, CancellationToken token = default)
            => throw new Xunit.Sdk.XunitException("Nem indulhat definíciólekérés a hibás tervvel.");
    }
}
