using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class PlpgsqlExtractionTests
{
    private static string Function(string body) => $"CREATE OR REPLACE FUNCTION public.plpgsql_probe(p_id integer) RETURNS SETOF integer LANGUAGE plpgsql AS $body${body}$body$;";
    private static SqlRewriteService Rewriter() => new(SqlRewriteRuleFactory.CreateDefault());

    [Fact]
    public void InsertReturningIsNotExtractedAsAnIndependentInsertSource()
    {
        var document = PlpgsqlRoutineDocument.Parse("CREATE PROCEDURE public.probe() LANGUAGE plpgsql AS $$DECLARE n integer; BEGIN INSERT INTO target_table(id) SELECT id FROM orders WHERE id IN (1,1) RETURNING id INTO n; END;$$;");
        Assert.DoesNotContain(document.Selects, fragment => fragment.Context == RoutineQueryContext.InsertSelect);
        Assert.Equal(document.Definition, document.BuildReplacement(new Dictionary<int, string>()));
    }

    [Fact]
    public void NativeGrammarFindsStaticQueriesInsideDeclarationsBranchesAndLoops()
    {
        string definition = Function("""

            DECLARE v_limit integer := p_id; n integer; r record;
            BEGIN
              IF p_id > 0 THEN
                RETURN QUERY SELECT o.id FROM orders o WHERE o.id IN (1,1) AND o.customer_id = v_limit;
              ELSE
                SELECT count(*) INTO STRICT n FROM orders WHERE customer_id = p_id;
                FOR r IN SELECT o.id FROM orders o WHERE o.id IN (2,2) LOOP
                  n := n + 1;
                END LOOP;
              END IF;
            END;
            """);
        var document = PlpgsqlRoutineDocument.Parse(definition);
        Assert.Empty(document.UnsupportedReasons);
        Assert.Equal([RoutineQueryContext.ReturnQuery, RoutineQueryContext.SelectInto, RoutineQueryContext.ForQuery], document.Selects.Select(s => s.Context));
        Assert.Contains("v_limit", document.VariableNames);
        Assert.Contains(document.Queries, query => query.Sql == "p_id > 0" && query.Tree is not null);
        Assert.Equal("INTO STRICT n", document.Selects[1].IntoClause);
        Assert.DoesNotContain("v_limit", document.Selects[0].RewriteSql);
        Assert.Contains("$1000000", document.Selects[0].RewriteSql);
        Assert.Contains("v_limit", document.Selects[0].RestoreBindings(document.Selects[0].RewriteSql));
        foreach (var fragment in document.Selects) Assert.Equal(fragment.OriginalText, document.Body.Substring(fragment.Start, fragment.Length));
    }

    [Fact]
    public void ReinsertChangesOnlySelectedOccurrenceAndPreservesProceduralCode()
    {
        string definition = Function("BEGIN IF p_id>0 THEN RETURN QUERY SELECT id FROM orders WHERE id IN (1,1); RETURN QUERY SELECT id FROM orders WHERE id IN (1,1); END IF; END;");
        var document = PlpgsqlRoutineDocument.Parse(definition);
        Assert.Equal(2, document.Selects.Count);
        var second = document.Selects[1];
        string changedSql = Rewriter().SuggestCombined(second.RewriteSql)!.SuggestedSql;
        string changed = document.BuildReplacement(new Dictionary<int, string> { [second.Number] = changedSql });
        Assert.Contains("IF p_id>0 THEN", changed);
        Assert.Contains("RETURN QUERY SELECT id FROM orders WHERE id IN (1,1);", changed);
        Assert.Contains("WHERE id = 1", changed);
        Assert.EndsWith("END IF; END;$body$;", changed);
        Assert.Equal(2, PlpgsqlRoutineDocument.Parse(changed).Selects.Count);
        Assert.Equal(definition, document.BuildReplacement(new Dictionary<int, string>()));
    }

    [Fact]
    public void UnicodeCommentsQuotedSemicolonsAndFakeSqlStayOutsideSubstitution()
    {
        string definition = Function("""

            -- őrizzük meg: SELECT id FROM orders WHERE id IN (1,1);
            DECLARE szöveg text := $fake$RETURN QUERY SELECT id FROM orders; 'árvíz'$fake$;
            BEGIN
              /* ő; /* nested SELECT */ */
              RETURN QUERY WITH source AS (SELECT id FROM orders WHERE status = 'ő; SELECT')
                SELECT id FROM source WHERE id IN (1,1);
            END;
            """);
        var document = PlpgsqlRoutineDocument.Parse(definition);
        var fragment = Assert.Single(document.Selects);
        string rewritten = Rewriter().SuggestCombined(fragment.RewriteSql)!.SuggestedSql;
        string changed = document.BuildReplacement(new Dictionary<int, string> { [1] = rewritten });
        Assert.Contains("-- őrizzük meg: SELECT id FROM orders WHERE id IN (1,1);", changed);
        Assert.Contains("$fake$RETURN QUERY SELECT id FROM orders; 'árvíz'$fake$", changed);
        Assert.Contains("/* ő; /* nested SELECT */ */", changed);
        Assert.Contains("'ő; SELECT'", changed);
        Assert.Single(PlpgsqlRoutineDocument.Parse(changed).Selects);
    }

    [Fact]
    public void SelectIntoStrictAndPerformWrappersSurviveReinsertion()
    {
        string definition = """
            CREATE PROCEDURE public.plpgsql_probe(IN p_id integer, OUT result integer) LANGUAGE plpgsql AS $$
            BEGIN
              SELECT /* ő */ count(*) INTO /* cél */ STRICT result FROM orders WHERE id IN (1,1);
              PERFORM 1 FROM orders WHERE id IN (2,2);
            END; $$;
            """;
        var document = PlpgsqlRoutineDocument.Parse(definition);
        Assert.Empty(document.UnsupportedReasons);
        Assert.Equal(2, document.Selects.Count);
        var rewrites = document.Selects.ToDictionary(f => f.Number, f => Rewriter().SuggestCombined(f.RewriteSql)!.SuggestedSql);
        string changed = document.BuildReplacement(rewrites);
        Assert.Contains("INTO /* cél */ STRICT result", changed);
        Assert.Contains("PERFORM", changed);
        var reparsed = PlpgsqlRoutineDocument.Parse(changed);
        Assert.Equal(2, reparsed.Selects.Count);
        Assert.Equal("INTO /* cél */ STRICT result", reparsed.Selects[0].IntoClause);
        Assert.Equal(RoutineQueryContext.Perform, reparsed.Selects[1].Context);
    }

    [Theory]
    [InlineData("SELECT count(*) FROM orders WHERE id IN (1,1) INTO STRICT n")]
    [InlineData("SELECT count(*) INTO n FROM orders WHERE id IN (1,1)")]
    [InlineData("SELECT INTO n count(*) FROM orders WHERE id IN (1,1)")]
    public void DifferentIntoPositionsKeepTheSameTarget(string statement)
    {
        var document = PlpgsqlRoutineDocument.Parse("CREATE PROCEDURE public.probe(OUT n integer) LANGUAGE plpgsql AS $$BEGIN " + statement + "; END;$$;");
        var fragment = Assert.Single(document.Selects);
        Assert.Empty(document.UnsupportedReasons);
        string changed = document.BuildReplacement(new Dictionary<int, string> { [1] = Rewriter().SuggestCombined(fragment.RewriteSql)!.SuggestedSql });
        var reparsed = PlpgsqlRoutineDocument.Parse(changed);
        Assert.Equal(fragment.IntoClause, Assert.Single(reparsed.Selects).IntoClause);
    }

    [Fact]
    public void DynamicSqlIsReportedButIndependentStaticQueryCanStillBeOptimized()
    {
        var document = PlpgsqlRoutineDocument.Parse(Function("BEGIN EXECUTE 'SELECT id FROM orders WHERE id IN (1,1)'; RETURN QUERY SELECT id FROM orders WHERE id IN (2,2); END;"));
        var fragment = Assert.Single(document.Selects);
        Assert.Contains(document.UnsupportedReasons, r => r.Contains("dinamikus"));
        Assert.Contains("dinamikus", RoutineSelectContext.FromPlpgsql(document).BlockReason(fragment.RewriteSql, new Dictionary<int, int>(), []));
        string changed = document.BuildReplacement(new Dictionary<int, string> { [1] = Rewriter().SuggestCombined(document.Selects[0].RewriteSql)!.SuggestedSql });
        Assert.Contains("EXECUTE 'SELECT id FROM orders WHERE id IN (1,1)'", changed);
    }

    [Fact]
    public void InsertSelectPreservesInsertTargetAndDoesNotExtractSqlFromLiterals()
    {
        var document = PlpgsqlRoutineDocument.Parse("""
            CREATE PROCEDURE public.plpgsql_probe() LANGUAGE plpgsql AS $$
            BEGIN
              INSERT INTO target_table(id) WITH source AS (SELECT id FROM orders) SELECT id FROM source WHERE id IN (1,1);
              UPDATE target_table SET id=2 WHERE id=1;
            END; $$;
            """);
        var fragment = Assert.Single(document.Selects);
        Assert.Equal(RoutineQueryContext.InsertSelect, fragment.Context);
        string changed = document.BuildReplacement(new Dictionary<int, string> { [1] = Rewriter().SuggestCombined(fragment.RewriteSql)!.SuggestedSql });
        Assert.Contains("INSERT INTO target_table(id) WITH source", changed);
        Assert.Contains("UPDATE target_table SET id=2 WHERE id=1;", changed);
        Assert.Single(PlpgsqlRoutineDocument.Parse(changed).Selects);
    }

    [Fact]
    public void VariableReferencesNeverBecomeColumnMetadataTargets()
    {
        var document = PlpgsqlRoutineDocument.Parse(Function("DECLARE v_amount numeric := 10; BEGIN RETURN QUERY SELECT o.id FROM orders o WHERE v_amount+1>5 AND o.amount+1>5 AND o.id=p_id; END;"));
        var fragment = Assert.Single(document.Selects);
        var suggestion = Rewriter().SuggestCombined(fragment.RewriteSql)!;
        Assert.DoesNotContain(suggestion.AppliedSteps, step => step.MetadataRequirement?.Column.Column == "v_amount");
        string changed = document.BuildReplacement(new Dictionary<int, string> { [1] = suggestion.SuggestedSql });
        Assert.Contains("v_amount + 1", changed);
        Assert.Contains("p_id", changed);
        Assert.DoesNotContain("$100000", changed);
        Assert.Throws<InvalidOperationException>(() => document.BuildReplacement(new Dictionary<int, string> { [1] = "SELECT $1000999 FROM orders" }));
    }

    [Fact]
    public void ReinsertionRejectsUnknownFragmentsAndBodyDelimiterCollisions()
    {
        var document = PlpgsqlRoutineDocument.Parse(Function("BEGIN RETURN QUERY SELECT id FROM orders WHERE id = p_id; END;"));
        Assert.Throws<ArgumentException>(() => document.BuildReplacement(new Dictionary<int, string> { [2] = "SELECT id FROM orders" }));
        Assert.Throws<InvalidOperationException>(() => document.BuildReplacement(new Dictionary<int, string> { [1] = "SELECT '$body$' FROM orders" }));
    }

    [Theory]
    [InlineData("DELETE FROM orders")]
    [InlineData("SELECT 1; SELECT 2")]
    public void ReinsertionRequiresASingleSelect(string replacement)
    {
        var document = PlpgsqlRoutineDocument.Parse(Function("BEGIN RETURN QUERY SELECT id FROM orders WHERE id = p_id; END;"));
        Assert.Throws<ArgumentException>(() => document.BuildReplacement(new Dictionary<int, string> { [1] = replacement }));
    }

    [Fact]
    public void ScalarSubqueriesInDeclarationsAssignmentsConditionsAndReturnsAreExtracted()
    {
        string definition = """
            CREATE FUNCTION public.scalar_probe(p_id integer) RETURNS integer LANGUAGE plpgsql AS $$
            DECLARE n integer :=
              (SELECT count(*) FROM orders WHERE id IN (1,1));
            BEGIN
              n := (SELECT count(*) FROM orders WHERE id IN (2,2));
              IF
                (SELECT count(*) FROM orders WHERE id IN (3,3)) > p_id THEN
                RETURN (WITH source AS (SELECT id FROM orders) SELECT count(*) FROM source WHERE id IN (4,4));
              END IF;
              RETURN n;
            END; $$;
            """;
        var document = PlpgsqlRoutineDocument.Parse(definition);
        Assert.Empty(document.UnsupportedReasons);
        Assert.Equal(4, document.Selects.Count);
        Assert.All(document.Selects, fragment => Assert.Equal(RoutineQueryContext.NestedQuery, fragment.Context));
        var rewritten = document.Selects.ToDictionary(f => f.Number, f => Rewriter().SuggestCombined(f.RewriteSql)!.SuggestedSql);
        string changed = document.BuildReplacement(rewritten);
        Assert.Contains("DECLARE n integer :=", changed);
        Assert.Contains("n := (SELECT", changed);
        Assert.Contains(") > p_id THEN", changed);
        Assert.Contains("RETURN (WITH", changed);
        Assert.Equal(4, PlpgsqlRoutineDocument.Parse(changed).Selects.Count);
    }

    [Fact]
    public void NestedSelectsInWriteStatementsPreserveTheirSurroundings()
    {
        string definition = """
            CREATE PROCEDURE public.write_probe() LANGUAGE plpgsql AS $$
            BEGIN
              UPDATE target_table SET id=2 WHERE id IN (SELECT id FROM orders WHERE id IN (1,1));
              DELETE FROM target_table WHERE id NOT IN (SELECT id FROM orders WHERE id IN (2,2));
              INSERT INTO target_table(id) VALUES ((SELECT id FROM orders WHERE id IN (3,3) LIMIT 1));
              RAISE NOTICE '(SELECT id FROM orders WHERE id IN (4,4))';
            END; $$;
            """;
        var document = PlpgsqlRoutineDocument.Parse(definition);
        Assert.Empty(document.UnsupportedReasons);
        Assert.Equal(3, document.Selects.Count);
        var rewritten = document.Selects.ToDictionary(f => f.Number, f => Rewriter().SuggestCombined(f.RewriteSql)!.SuggestedSql);
        string changed = document.BuildReplacement(rewritten);
        Assert.Contains("UPDATE target_table SET id=2 WHERE id IN (SELECT", changed);
        Assert.Contains("DELETE FROM target_table WHERE id NOT IN (SELECT", changed);
        Assert.Contains("INSERT INTO target_table(id) VALUES ((SELECT", changed);
        Assert.Contains("RAISE NOTICE '(SELECT id FROM orders WHERE id IN (4,4))';", changed);
        Assert.Equal(3, PlpgsqlRoutineDocument.Parse(changed).Selects.Count);
    }

    [Fact]
    public void AmbiguousIdenticalScalarExpressionsOnOneLineRemainUntouched()
    {
        var document = PlpgsqlRoutineDocument.Parse("CREATE PROCEDURE public.duplicate_probe() LANGUAGE plpgsql AS $$DECLARE n integer; BEGIN n := (SELECT count(*) FROM orders WHERE id IN (1,1)); n := (SELECT count(*) FROM orders WHERE id IN (1,1)); END;$$;");
        Assert.Empty(document.Selects);
        Assert.Contains(document.UnsupportedReasons, reason => reason.Contains("nem egyértelmű"));
        Assert.Equal(document.Definition, document.BuildReplacement(new Dictionary<int, string>()));
    }

    [Theory]
    [InlineData("DECLARE n text := (SELECT 'SELECT 1' FROM orders WHERE id IN (1,1) LIMIT 1); BEGIN PERFORM n; END;")]
    [InlineData("DECLARE n text\n:=\n(SELECT 'SELECT 1' FROM orders WHERE id IN (1,1) LIMIT 1); BEGIN PERFORM n; END;")]
    [InlineData("IF (SELECT 'SELECT 1' FROM orders WHERE id IN (1,1) LIMIT 1) = 'SELECT 1' THEN NULL; END IF;")]
    public void ScalarExpressionCannotAttachToAnIdenticalEarlierDynamicBuilder(string statement)
    {
        string definition = "CREATE PROCEDURE public.ambiguous_probe() LANGUAGE plpgsql AS $$BEGIN EXECUTE (SELECT 'SELECT 1' FROM orders WHERE id IN (1,1) LIMIT 1); " + statement + " END;$$;";
        var document = PlpgsqlRoutineDocument.Parse(definition);
        Assert.DoesNotContain(document.Selects, fragment => fragment.Context == RoutineQueryContext.NestedQuery);
        Assert.Contains(document.UnsupportedReasons, reason => reason.Contains("dinamikus"));
        Assert.Equal(definition, document.BuildReplacement(new Dictionary<int, string>()));
    }

    [Fact]
    public void DynamicQueryBuilderSubqueriesRemainExcluded()
    {
        var document = PlpgsqlRoutineDocument.Parse(Function("BEGIN RETURN QUERY EXECUTE (SELECT 'SELECT id FROM orders' FROM orders WHERE id IN (1,1) LIMIT 1); END;"));
        Assert.Empty(document.Selects);
        Assert.Contains(document.UnsupportedReasons, reason => reason.Contains("dinamikus"));
    }

    [Fact]
    public void VariableDirectivesInsideCommentsOrTextDoNotDisableExtraction()
    {
        var document = PlpgsqlRoutineDocument.Parse(Function("-- #variable_conflict use_column\nBEGIN PERFORM '#variable_conflict use_column'; RETURN QUERY SELECT id FROM orders WHERE id IN (1,1); END;"));
        Assert.Empty(document.UnsupportedReasons);
        Assert.Equal(2, document.Selects.Count);
        var guarded = PlpgsqlRoutineDocument.Parse(Function("#variable_conflict use_column\nBEGIN RETURN QUERY SELECT id FROM orders WHERE id IN (1,1); END;"));
        Assert.Empty(guarded.Selects);
        Assert.NotEmpty(guarded.UnsupportedReasons);
    }

    [PostgreSqlMetadataFact]
    public async Task ReinsertedFunctionAndProcedureCompileAndPreserveResultsInPostgresql()
    {
        string? connectionString = Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        string schema = "plpgsql_extract_" + Guid.NewGuid().ToString("N");
        await using (var setup = new NpgsqlCommand($"CREATE SCHEMA {schema}; CREATE TABLE {schema}.orders(id integer,customer_id integer); INSERT INTO {schema}.orders VALUES(1,1),(2,2),(3,1)", connection, transaction)) await setup.ExecuteNonQueryAsync();
        string definition = $"CREATE FUNCTION {schema}.probe(p_id integer) RETURNS SETOF integer LANGUAGE plpgsql AS $$ DECLARE n integer; r record; BEGIN IF p_id>0 THEN SELECT count(*) INTO STRICT n FROM {schema}.orders WHERE customer_id=p_id; FOR r IN SELECT id FROM {schema}.orders WHERE id IN (1,1,3) LOOP RETURN NEXT r.id; END LOOP; ELSE RETURN QUERY SELECT id FROM {schema}.orders WHERE id IN (2,2); END IF; END; $$";
        var document = PlpgsqlRoutineDocument.Parse(definition);
        Assert.Equal(3, document.Selects.Count);
        var changes = document.Selects.Select(f => (f, suggestion: Rewriter().SuggestCombined(f.RewriteSql))).Where(x => x.suggestion is not null).ToDictionary(x => x.f.Number, x => x.suggestion!.SuggestedSql);
        string changed = document.BuildReplacement(changes);
        await using (var create = new NpgsqlCommand(definition, connection, transaction)) await create.ExecuteNonQueryAsync();
        await using var query = new NpgsqlCommand($"SELECT array_agg(v ORDER BY v) FROM {schema}.probe(@id) v", connection, transaction);
        query.Parameters.AddWithValue("id", 1);
        var before = (int[])(await query.ExecuteScalarAsync())!;
        await using (var create = new NpgsqlCommand(changed.Replace("CREATE FUNCTION", "CREATE OR REPLACE FUNCTION"), connection, transaction)) await create.ExecuteNonQueryAsync();
        Assert.Equal(before, (int[])(await query.ExecuteScalarAsync())!);
        string procedure = $"CREATE PROCEDURE {schema}.count_orders(OUT result integer) LANGUAGE plpgsql AS $$ BEGIN SELECT count(*) INTO STRICT result FROM {schema}.orders WHERE id IN (1,1); END; $$";
        var procedureDoc = PlpgsqlRoutineDocument.Parse(procedure);
        string procedureChanged = procedureDoc.BuildReplacement(new Dictionary<int, string> { [1] = Rewriter().SuggestCombined(procedureDoc.Selects[0].RewriteSql)!.SuggestedSql });
        await using (var create = new NpgsqlCommand(procedureChanged, connection, transaction)) await create.ExecuteNonQueryAsync();
        await using var call = new NpgsqlCommand($"CALL {schema}.count_orders(NULL)", connection, transaction);
        Assert.Equal(1, (int)(await call.ExecuteScalarAsync())!);
        await transaction.RollbackAsync();
    }
}
