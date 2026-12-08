using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineBatchAnalysisTests
{
    private static RoutineSource Source(string body, string language = "sql", string parameters = "") =>
        new(new(1, "public", "sample", "f", parameters), $"CREATE FUNCTION public.sample({parameters}) RETURNS SETOF integer LANGUAGE {language} AS $body${body}$body$;");
    private static RoutineBatchAnalysisService Service() => new(new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault()));

    [Fact]
    public void ScanListsOnlySelectsWithActualRewriteSuggestions()
    {
        var source = Source("SELECT id FROM items WHERE id IN (42); SELECT id FROM items; SELECT id FROM items WHERE id IN (7);");
        var result = Service().Scan([source]);
        Assert.Equal(1, result.RoutineCount); Assert.Equal(3, result.SelectCount);
        Assert.Equal([1, 3], result.Candidates.Select(c => c.SelectNumber)); Assert.Empty(result.Skipped);
        Assert.All(result.Candidates, c => Assert.Contains("id =", Assert.Single(c.Suggestions).SuggestedSql));
    }

    [Fact]
    public void ParserKeepsQuotedSemicolonsAndUnicodeTogether()
    {
        var extracted = RoutineSelectExtractor.Extract(Source("SELECT 'árvíz; -- üzenet' FROM items WHERE id IN (42); SELECT $$one;two$$ FROM items WHERE id IN (7);").Definition);
        Assert.Null(extracted.SkipReason); Assert.Equal(2, extracted.Selects.Count);
        Assert.Contains("árvíz; -- üzenet", extracted.Selects[0].Preparation.BodySql);
    }

    [Fact]
    public void StraightLinePlpgsqlReturnQueriesAreExtractedWithoutRunningRoutine()
    {
        var source = Source("BEGIN /* first ; /* nested */ */ RETURN QUERY SELECT id FROM items WHERE id IN (42); -- next\n RETURN QUERY SELECT id FROM items WHERE id IN (7); RETURN; END;", "plpgsql");
        var result = Service().Scan([source]);
        Assert.Equal(2, result.Candidates.Count); Assert.Empty(result.Skipped);
    }

    [Fact]
    public void PlpgsqlQuotedTextDoesNotCreateFakeReturnQueries()
    {
        var source = Source("BEGIN RETURN QUERY SELECT $$; RETURN QUERY DELETE FROM items;$$ FROM items WHERE id IN (42); END;", "plpgsql");
        var result = Service().Scan([source]);
        var candidate = Assert.Single(result.Candidates);
        Assert.Contains("RETURN QUERY DELETE", candidate.Preparation.BodySql);
    }

    [Theory]
    [InlineData("BEGIN EXECUTE 'SELECT id FROM items WHERE id IN (42)'; END;")]
    [InlineData("DECLARE p integer := 42; BEGIN RETURN QUERY SELECT id FROM items WHERE id IN (p); END;")]
    [InlineData("BEGIN IF true THEN RETURN QUERY SELECT id FROM items WHERE id IN (42); END IF; END;")]
    [InlineData("BEGIN DELETE FROM items; RETURN QUERY SELECT id FROM items WHERE id IN (42); END;")]
    [InlineData("BEGIN RETURN QUERY EXECUTE 'SELECT id FROM items WHERE id IN (42)'; END;")]
    public void PlpgsqlStateControlAndDynamicSqlAreExplicitlySkipped(string body)
    {
        var result = Service().Scan([Source(body, "plpgsql")]);
        Assert.Empty(result.Candidates); Assert.False(string.IsNullOrWhiteSpace(Assert.Single(result.Skipped).Reason));
    }

    [Theory]
    [InlineData("DELETE FROM items; SELECT id FROM items WHERE id IN (42);")]
    [InlineData("SELECT id INTO temp snapshot FROM items WHERE id IN (42)")]
    [InlineData("SELECT id FROM items WHERE id IN (42) FOR UPDATE")]
    [InlineData("WITH removed AS (DELETE FROM items RETURNING id) SELECT id FROM removed WHERE id IN (42)")]
    public void WritesAndLockingAreNotOfferedForMeasurement(string body)
    {
        var result = Service().Scan([Source(body)]);
        Assert.Empty(result.Candidates); Assert.Single(result.Skipped);
    }

    [Fact]
    public void TypedParameterPreparationDoesNotChangeStringLiterals()
    {
        var result = Service().Scan([Source("SELECT id FROM items WHERE id = p_id AND status IN ('p_id');", parameters: "p_id integer")]);
        var candidate = Assert.Single(result.Candidates);
        Assert.Equal("p_id", Assert.Single(candidate.Preparation.Parameters).Name);
        string sql = candidate.Preparation.BuildSql(["42"]);
        Assert.Contains("42::int", sql); Assert.Contains("'p_id'", sql);
        Assert.ThrowsAny<Exception>(() => candidate.Preparation.BuildSql(["42; DELETE FROM items"]));
    }

    [Fact]
    public void NestedReadOnlySelectsRemainOneCandidate()
    {
        var result = Service().Scan([Source("SELECT id FROM items WHERE id IN (42) AND EXISTS (SELECT 1 FROM other WHERE other.id = items.id)")]);
        Assert.Equal(1, result.SelectCount); Assert.Single(result.Candidates);
    }

    [Fact]
    public void ScanDoesNotUseSearchLimit()
    {
        var sources = Enumerable.Range(1, 250).Select(i => Source($"SELECT id FROM items WHERE id IN ({i})")).ToArray();
        Assert.Equal(250, Service().Scan(sources).Candidates.Count);
    }

    [Fact]
    public async Task CancelledCatalogScanDoesNotOpenConnection()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgreSqlRoutineCatalogService().ListAllAsync(new(), "", "", cts.Token));
        Assert.ThrowsAny<OperationCanceledException>(() => Service().Scan([Source("SELECT 1")], cts.Token));
    }
}
