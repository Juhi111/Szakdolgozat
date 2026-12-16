using PgSqlParser;
using Xunit;

namespace Parser21.Tests;

public sealed class ParserProbeTests
{
    [Theory]
    [InlineData("id IN (7)", "id = 7")]
    [InlineData("id NOT IN (7)", "id <> 7")]
    [InlineData("id IN (NULL)", "id = NULL")]
    [InlineData("id IN ($1::integer)", "id = $1::integer")]
    [InlineData("id IN (1,1,2)", "id IN (1,2)")]
    [InlineData("id NOT IN ('ő','ő','Ő')", "id NOT IN ('ő','Ő')")]
    [InlineData("id IN (1,NULL,1)", "id IN (1,NULL,1)")]
    [InlineData("id IN (random())", "id IN (random())")]
    [InlineData("id IN (SELECT id FROM other)", "id IN (SELECT id FROM other)")]
    public void RulesKeepExpectedStructureAndOrdering(string predicate, string expected)
    {
        string input = $"SELECT id FROM lab.orders WHERE {predicate} ORDER BY id LIMIT 5";
        string output = RewriteProbe.Rewrite(input);
        var wanted = Parser.Parse($"SELECT id FROM lab.orders WHERE {expected} ORDER BY id LIMIT 5").GetValueOrThrow();
        Assert.True(wanted.EqualsIgnoringLocations(Parser.Parse(output).GetValueOrThrow()), output);
    }

    [Theory]
    [InlineData("Wanted Id")]
    [InlineData("Árvíztűrő")]
    [InlineData("a\"b")]
    [Trait("Category", "UpstreamCompatibility")]
    public void NativeRoutineDeparserPreservesQuotedParameterNames(string name)
    {
        string definition = $"CREATE FUNCTION lab.demo({PgIdentifier.Quote(name)} integer) RETURNS integer LANGUAGE sql AS $$SELECT $1$$";
        var tree = Parser.Parse(definition).GetValueOrThrow();
        string output = tree.Deparse().GetValueOrThrow();
        Assert.Equal(name, Parser.Parse(output).GetValueOrThrow().Stmts[0].Stmt.CreateFunctionStmt.Parameters[0].FunctionParameter.Name);
    }

    [Fact]
    public void SqlRoutineCanReuseTheSameRewriteProbe()
    {
        var tree = Parser.Parse("CREATE FUNCTION lab.demo(p integer) RETURNS integer LANGUAGE sql AS $$SELECT id FROM lab.orders WHERE id IN (7)$$").GetValueOrThrow();
        var body = tree.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String;
        body.Sval = RewriteProbe.Rewrite(body.Sval);
        var output = Parser.Parse(tree.Deparse().GetValueOrThrow()).GetValueOrThrow();
        Assert.Contains("id = 7", output.Stmts[0].Stmt.CreateFunctionStmt.Options.Single(n => n.DefElem.Defname == "as").DefElem.Arg.List.Items[0].String.Sval);
    }

    [Fact]
    public void PlpgsqlQueriesIncludeExpressionsAndDynamicBuildersNotOnlyStandaloneSelects()
    {
        const string definition = """
            CREATE FUNCTION lab.demo(p integer) RETURNS SETOF integer LANGUAGE plpgsql AS $$
            DECLARE n integer;
            BEGIN
              IF p > 0 THEN
                SELECT count(*) INTO STRICT n FROM lab.orders WHERE id IN (7);
                RETURN QUERY SELECT id FROM lab.orders WHERE id IN (7,7,8);
              END IF;
              EXECUTE 'SELECT ' || p;
            END; $$;
            """;
        var function = Assert.Single(Parser.ParsePlpgsqlFunctions(definition).GetValueOrThrow());
        Assert.Contains(function.Statements(), node => node.Kind.Contains("return_query"));
        var queries = function.ParseQueries().ToArray();
        Assert.Contains(queries, q => q.Sql.Contains("p > 0"));
        Assert.Contains(queries, q => q.Sql.Contains("count(*)"));
        Assert.Contains(queries, q => q.Sql.Contains("SELECT ' || p"));
        var query = Assert.Single(queries.Where(q => q.Sql.Contains("id IN (7,7,8)")));
        Assert.Null(query.Error);
        Assert.NotNull(query.Tree);
        Assert.Contains("IN (7, 8)", RewriteProbe.Rewrite(query.Sql));
    }

    [Fact]
    public void UnicodeStatementTextUsesLibraryOffsetMapping()
    {
        const string sql = "-- ő és 😀\nSELECT 'árvíz'; SELECT \"Ő\" FROM lab.orders";
        var tree = Parser.Parse(sql).GetValueOrThrow();
        Assert.Equal("SELECT 'árvíz'", tree.Stmts[0].GetText(sql));
        Assert.Equal("SELECT \"Ő\" FROM lab.orders", tree.Stmts[1].GetText(sql));
        var scan = Parser.Scan(sql).GetValueOrThrow();
        Assert.Contains(scan.Tokens, token => sql[token.Start..token.End] == "\"Ő\"");
    }

    [Fact]
    public void NativeNodeBuildersKeepDateRangeAndTypes()
    {
        var range = Ast.And(Ast.Op(">=", Ast.Column("o", "day"), Ast.Cast(Ast.Param(1), "date")),
            Ast.Op("<", Ast.Column("o", "day"), Ast.Expression("$1::date + 1")));
        Assert.True(Ast.Expression(range.Deparse().GetValueOrThrow()).EqualsIgnoringLocations(Ast.Expression("o.day >= $1::date AND o.day < $1::date + 1")));
        Assert.NotEmpty(range.Deparse().GetValueOrThrow());
    }
}
