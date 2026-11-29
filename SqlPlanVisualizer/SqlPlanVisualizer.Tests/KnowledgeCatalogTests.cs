using System.Globalization;
using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Knowledge;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;
namespace SqlPlanVisualizer.Tests;

public class KnowledgeCatalogTests
{
    [Theory]
    [InlineData("LEFT_JOIN_NULL_REJECTING_FILTER", "left-join-filter")]
    [InlineData("TIMESTAMP_BETWEEN_BOUNDARY", "timestamp-between")]
    [InlineData("ROW_ESTIMATE_MISMATCH", "row-estimates")]
    public void RuleLinksSurviveOverviewGrouping(string rule, string article)
    {
        var entry = new AnalysisHistoryEntry { SqlFindings = [new() { RuleId = rule, Description = "a" }, new() { RuleId = rule, Description = "b" }] };
        var item = Assert.Single(AnalysisOverview.Create(entry));
        Assert.Equal(2, item.Evidence.Count);
        Assert.Equal(article, KnowledgeCatalog.ForRule(item.RuleId)!.Id);
        entry = new AnalysisHistoryEntry { PlanFindings = [new() { RuleId = rule }] };
        Assert.Equal(article, KnowledgeCatalog.ForRule(Assert.Single(AnalysisOverview.Create(entry)).RuleId)!.Id);
    }
    [Theory]
    [InlineData("EJFEL", "timestamp-between")]
    [InlineData("kulso osszekapcsolas", "left-join-filter")]
    [InlineData("statisztika", "row-estimates")]
    public void SearchHandlesHungarianAccentsAndMultipleWords(string search, string id)
        => Assert.Contains(KnowledgeCatalog.Search(search), a => a.Id == id);
    [Fact]
    public void UnknownLinkAndEmptySearchAreHandled()
    {
        Assert.Null(KnowledgeCatalog.ForRule("UNKNOWN"));
        Assert.Empty(KnowledgeCatalog.Search("nincsenilyentema123"));
        Assert.Equal(3, KnowledgeCatalog.Search(" ").Count());
    }
    [Fact]
    public void ArticlesHaveCompleteTeachingContentAndValidSql()
    {
        Assert.Equal(3, KnowledgeCatalog.Articles.Count);
        foreach (var article in KnowledgeCatalog.Articles)
        {
            Assert.NotEmpty(article.Title); Assert.NotEmpty(article.Summary); Assert.NotEmpty(article.Risk);
            Assert.True(article.Sections.Length >= 3); Assert.True(article.Examples.Length >= 2);
            Assert.All(article.Sources, s => Assert.StartsWith("https://", s.Url));
            foreach (var example in article.Examples.Where(e => e.Visual != "estimate"))
            {
                var parsed = new PostgreSqlQueryService().ParseSummary(example.Sql);
                Assert.True(parsed.IsSuccess, parsed.ErrorMessage);
                Assert.Single(parsed.Statements);
            }
        }
    }
    [PostgreSqlMetadataFact]
    public async Task DisplayedExampleResultsMatchActualPostgreSqlResults()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION"));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var setup = new NpgsqlCommand("""
            CREATE TEMP TABLE customers(id int, name text) ON COMMIT DROP;
            CREATE TEMP TABLE orders(id int, customer_id int, status text) ON COMMIT DROP;
            CREATE TEMP TABLE events(id int, ts timestamp) ON COMMIT DROP;
            INSERT INTO customers VALUES (1,'Anna'),(2,'Béla'),(3,'Csilla');
            INSERT INTO orders VALUES (11,1,'paid'),(12,2,'new');
            INSERT INTO events VALUES (1,'2024-01-31 00:00'),(2,'2024-01-31 12:00'),(3,'2024-02-01 00:00');
            """, connection, transaction)) await setup.ExecuteNonQueryAsync();
        foreach (var example in KnowledgeCatalog.Articles.SelectMany(a => a.Examples).Where(e => e.Visual != "estimate"))
        {
            await using var command = new NpgsqlCommand(example.Sql, connection, transaction);
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();
            while (await reader.ReadAsync())
            {
                var values = new List<string>();
                for (int i = 0; i < reader.FieldCount; i++) values.Add(reader.IsDBNull(i) ? "NULL" : reader.GetValue(i) is DateTime date ? date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)!);
                rows.Add(string.Join("|", values));
            }
            Assert.Equal(example.Result.Rows.Select(r => string.Join("|", r.Values)).OrderBy(s => s), rows.OrderBy(s => s));
        }
        await transaction.RollbackAsync();
    }
}
