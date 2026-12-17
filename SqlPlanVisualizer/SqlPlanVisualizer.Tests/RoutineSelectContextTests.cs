using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineSelectContextTests
{
    private static readonly RoutineInputParameter[] Parameters = [new("p", "integer"), new("q", "integer")];

    [Theory]
    [InlineData("probe.p := p + 1;", 0)]
    [InlineData("probe.q = q + 1;", 1)]
    [InlineData("GET DIAGNOSTICS q = ROW_COUNT;", 1)]
    [InlineData("FOREACH q IN ARRAY ARRAY[1, 2] LOOP NULL; END LOOP;", 1)]
    public void AssignmentTargetsAreResolvedWithoutMarkingTheOtherInput(string body, int changed)
    {
        var context = Context($"BEGIN {body} END;");
        Assert.Contains("módosítja", Reason(context, changed));
        Assert.Empty(Reason(context, 1 - changed));
    }

    [Fact]
    public void RowTargetsKeepBothInputNames()
    {
        var context = Context("BEGIN SELECT 1, 2 INTO p, q; END;");
        Assert.Contains("módosítja", Reason(context, 0));
        Assert.Contains("módosítja", Reason(context, 1));
    }

    [Fact]
    public void ArrayIndexInputIsReadRatherThanAssigned()
    {
        var context = Context("DECLARE a integer[]; BEGIN a[p] := q; END;");
        Assert.Empty(Reason(context, 0));
        Assert.Empty(Reason(context, 1));
    }

    [Theory]
    [InlineData("DECLARE a integer := lab.side_effect(); BEGIN NULL; END;")]
    [InlineData("DECLARE a integer[]; BEGIN a[lab.side_effect()] := 1; END;")]
    [InlineData("DECLARE a integer; BEGIN a := lab.side_effect(); END;")]
    public void SideEffectsInInitializersAndAssignmentsBlockIndependentMeasurement(string body)
    {
        var context = Context(body);
        Assert.Contains("mellékhatás", Reason(context, 0));
    }

    [Fact]
    public void QuotedUnicodeAssignmentKeepsTheParameterIdentity()
    {
        var document = PlpgsqlRoutineDocument.Parse("""
            CREATE FUNCTION probe("Ár 😀" integer) RETURNS void LANGUAGE plpgsql AS $$
            BEGIN "Ár 😀" := "Ár 😀" + 1; END;
            $$;
            """);
        var context = RoutineSelectContext.FromPlpgsql(document);
        Assert.Contains("Ár 😀", context.BlockReason("SELECT 1", new Dictionary<int, int> { [1] = 0 }, [new("Ár 😀", "integer")]));
    }

    [Fact]
    public void DynamicReturnQueryStillBlocksTheStaticSelect()
    {
        var document = PlpgsqlRoutineDocument.Parse("""
            CREATE FUNCTION probe(p integer, q integer) RETURNS SETOF integer LANGUAGE plpgsql AS $$
            BEGIN
                RETURN QUERY EXECUTE 'SELECT ' || p;
                RETURN QUERY SELECT id FROM orders WHERE id IN (1, 1);
            END;
            $$;
            """);
        Assert.Single(document.Selects);
        Assert.Contains("dinamikus", Reason(RoutineSelectContext.FromPlpgsql(document), 0));
    }

    private static RoutineSelectContext Context(string body) => RoutineSelectContext.FromPlpgsql(
        PlpgsqlRoutineDocument.Parse($"CREATE FUNCTION probe(p integer, q integer) RETURNS void LANGUAGE plpgsql AS $$ {body} $$;"));

    private static string Reason(RoutineSelectContext context, int parameter) =>
        context.BlockReason("SELECT 1", new Dictionary<int, int> { [1] = parameter }, Parameters);
}
