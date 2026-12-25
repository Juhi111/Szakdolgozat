using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineBatchAnalysisTests
{
    private static RoutineSource Source(string body, string language = "sql", string parameters = "") =>
        new(new(1, "public", "sample", "f", parameters), $"CREATE FUNCTION public.sample({parameters}) RETURNS SETOF integer LANGUAGE {language} AS $body${body}$body$;");

    [Fact]
    public void MultipleSelectsBecomeOneWholeRoutinePlan()
    {
        var source = Source("SELECT id FROM items WHERE id IN (42); SELECT id FROM items; SELECT id FROM items WHERE id IN (7);");
        var plan = new RoutineOptimizationPlanner().Prepare(source);
        Assert.Equal([1, 3], plan.Changes.Select(c => c.Number));
        Assert.Contains("SELECT id FROM items;", plan.ReplacementDefinition);
        Assert.All(plan.Changes, change => Assert.Contains("id =", change.SuggestedSql));
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void BatchEnumerationUsesExactlyTheSingleRoutinePlanner()
    {
        var source = Source("BEGIN IF true THEN RETURN QUERY SELECT id FROM items WHERE id IN (42); END IF; END;", "plpgsql");
        IRoutineOptimizationService service = new RoutineOptimizationService();
        var single = service.Prepare(source);
        var batch = new[] { source, Source("SELECT id FROM items WHERE id IN (7)") }.Select(service.Prepare).ToArray();
        Assert.True(single.HasChanges);
        Assert.Equal(single.ReplacementDefinition, batch[0].ReplacementDefinition);
        Assert.Equal(single.Changes.Select(c => c.SuggestedSql), batch[0].Changes.Select(c => c.SuggestedSql));
        Assert.All(batch, plan => Assert.True(plan.CanTest));
    }

    [Fact]
    public void QuotedTextAndCommentsDoNotCreateFakeQueries()
    {
        var source = Source("BEGIN /* first ; /* nested */ */ RETURN QUERY SELECT $$árvíz; RETURN QUERY DELETE FROM items;$$ FROM items WHERE id IN (42); END;", "plpgsql");
        var plan = new RoutineOptimizationPlanner().Prepare(source);
        var change = Assert.Single(plan.Changes);
        Assert.Contains("árvíz; RETURN QUERY DELETE", change.SuggestedSql);
        Assert.Contains("/* first ; /* nested */ */", plan.ReplacementDefinition);
    }

    [Fact]
    public void DynamicSqlIsReportedWithoutRemovingTheStaticSuggestion()
    {
        var source = Source("BEGIN EXECUTE 'SELECT id FROM items'; RETURN QUERY SELECT id FROM items WHERE id IN (42); END;", "plpgsql");
        var plan = new RoutineOptimizationPlanner().Prepare(source);
        Assert.Single(plan.Changes);
        Assert.False(plan.CanTest);
        Assert.False(string.IsNullOrWhiteSpace(plan.TestBlockReason));
        Assert.Contains("EXECUTE 'SELECT id FROM items'", plan.ReplacementDefinition);
    }

    [Fact]
    public void PlannerSupportsManyIndividuallySelectedRoutines()
    {
        IRoutineOptimizationService service = new RoutineOptimizationService();
        var plans = Enumerable.Range(1, 250).Select(i => service.Prepare(Source($"SELECT id FROM items WHERE id IN ({i})"))).ToArray();
        Assert.Equal(250, plans.Count(plan => plan.HasChanges));
    }

    [Fact]
    public async Task CancelledCatalogScanDoesNotOpenConnection()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgreSqlRoutineCatalogService().SearchAsync(new(), "", "", "", cts.Token));
    }
}
