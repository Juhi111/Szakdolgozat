using Npgsql;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineOptimizationPipelineTests
{
    [Fact]
    public void ProductPerformanceRewriteKeepsOrderingLimitAndTheCompleteRoutine()
    {
        const string definition = """
            CREATE OR REPLACE FUNCTION routine_lab.fn_product_performance(
                p_year int, p_min_revenue numeric = 0, p_min_rating numeric = 0, p_limit int = 200)
            RETURNS TABLE (product_id bigint, product_name text, brand text, order_count bigint,
                sold_quantity bigint, revenue numeric, average_rating numeric, review_count bigint)
            LANGUAGE plpgsql STABLE AS $$
            BEGIN
                IF p_year < 2000 OR p_year > 2100 THEN
                    RAISE EXCEPTION 'A megadott év kívül esik az elfogadott tartományon: %', p_year;
                END IF;

                RETURN QUERY
                WITH item_sales AS MATERIALIZED (
                    SELECT oi.product_id, oi.order_id, oi.quantity,
                        oi.quantity * oi.unit_price * (1 - oi.discount_pct / 100) AS line_revenue
                    FROM routine_lab.order_items oi
                    JOIN routine_lab.orders o ON o.order_id = oi.order_id
                    WHERE extract(year FROM o.order_date) = p_year
                      AND o.order_status NOT IN ('cancelled', 'returned')
                )
                SELECT DISTINCT p.product_id, p.product_name::text, p.brand::text,
                    count(DISTINCT s.order_id) AS order_count,
                    coalesce(sum(s.quantity), 0)::bigint AS sold_quantity,
                    coalesce(sum(s.line_revenue), 0)::numeric AS revenue,
                    (SELECT avg(r_avg.rating)::numeric FROM routine_lab.reviews r_avg
                        WHERE r_avg.product_id = p.product_id) AS average_rating,
                    (SELECT count(*) FROM routine_lab.reviews r_count
                        WHERE r_count.product_id = p.product_id) AS review_count
                FROM routine_lab.products p
                LEFT JOIN item_sales s ON s.product_id = p.product_id
                WHERE p.active = true
                  AND coalesce((SELECT avg(r_filter.rating)::numeric FROM routine_lab.reviews r_filter
                      WHERE r_filter.product_id = p.product_id), 0) >= p_min_rating
                GROUP BY p.product_id, p.product_name, p.brand
                HAVING coalesce(sum(s.line_revenue), 0) >= p_min_revenue
                ORDER BY 6 DESC, 2
                LIMIT p_limit;
            END;
            $$;
            """;
        var plan = Prepare("fn_product_performance", "f", definition);

        Assert.True(plan.HasChanges, string.Join(" ", plan.Notices));
        Assert.True(plan.CanTest, plan.TestBlockReason);
        var change = Assert.Single(plan.Changes);
        Assert.DoesNotContain("CASE", change.SuggestedSql);
        Assert.DoesNotContain("GREATEST", change.SuggestedSql);
        Assert.Contains("o.order_date >= pg_catalog.make_date(p_year::int, 1, 1)", change.SuggestedSql);
        Assert.Contains("o.order_date < pg_catalog.make_date(p_year::int + 1, 1, 1)", change.SuggestedSql);
        AssertQueryTail(change.OriginalSql, typedLimit: false);
        AssertQueryTail(change.SuggestedSql, typedLimit: true);
        AssertQueryTail(SqlDisplayFormatter.Format(change.SuggestedSql), typedLimit: true);
        foreach (string replacement in new[] { plan.ReplacementDefinition, SqlDisplayFormatter.FormatRoutineDefinition(plan.ReplacementDefinition) })
        {
            var routine = new PostgreSqlQueryParser().Parse(replacement).Stmts.Single().Stmt.CreateFunctionStmt;
            Assert.NotNull(routine);
            Assert.Equal("fn_product_performance", routine.Funcname[^1].String.Sval);
            Assert.Contains("IF p_year < 2000 OR p_year > 2100 THEN", replacement);
            Assert.Contains("RAISE EXCEPTION 'A megadott év kívül esik az elfogadott tartományon: %', p_year;", replacement);
            Assert.Contains("RETURN QUERY", replacement);
            Assert.Contains("END IF;", replacement);
            Assert.Contains("END;", replacement);
            AssertQueryTail(Assert.Single(PlpgsqlRoutineDocument.Parse(replacement).Selects).Sql, typedLimit: true);
        }
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);

        static void AssertQueryTail(string sql, bool typedLimit)
        {
            var select = new PostgreSqlQueryParser().Parse(sql).Stmts.Single().Stmt.SelectStmt;
            Assert.Equal(2, select.SortClause.Count);
            Assert.Equal(6, select.SortClause[0].SortBy.Node.AConst.Ival.Ival);
            Assert.Equal(PgSqlParser.SortByDir.SortbyDesc, select.SortClause[0].SortBy.SortbyDir);
            Assert.Equal(2, select.SortClause[1].SortBy.Node.AConst.Ival.Ival);
            Assert.NotNull(select.LimitCount);
            var limit = select.LimitCount;
            if (typedLimit)
            {
                Assert.NotNull(limit.TypeCast);
                limit = limit.TypeCast.Arg;
            }
            Assert.Equal("p_limit", Assert.Single(limit.ColumnRef.Fields).String.Sval);
        }
    }

    [Fact]
    public void SingleSqlRoutineKeepsParametersInReplacement()
    {
        var plan = Prepare("sql_report", "f", """
            CREATE FUNCTION routine_lab.sql_report(p_customer integer) RETURNS SETOF integer LANGUAGE sql STABLE AS $body$
            SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            $body$;
            """);

        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));
        Assert.Equal("sql", plan.Language);
        Assert.Equal("p_customer", Assert.Single(plan.Parameters).Name);
        var change = Assert.Single(plan.Changes);
        Assert.Contains("p_customer", change.SuggestedSql);
        Assert.DoesNotContain("'paid', 'paid'", change.SuggestedSql);
        Assert.Contains("p_customer", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void UnsupportedUnusedInputIsNotAdvertisedAsMeasurable()
    {
        var plan = Prepare("unused_payload", "f", """
            CREATE FUNCTION routine_lab.unused_payload(p_payload jsonb) RETURNS SETOF integer LANGUAGE sql AS $$
            SELECT o.id FROM routine_lab.orders o WHERE o.status IN ('paid', 'paid');
            $$;
            """);

        Assert.True(plan.HasChanges);
        Assert.False(plan.CanTest);
        var change = Assert.Single(plan.Changes);
        Assert.False(change.CanTest);
        Assert.Contains("p_payload", change.TestBlockReason);
        Assert.Contains("nem támogatott", plan.TestBlockReason);
    }

    [Fact]
    public void MultiStatementSqlRoutineUsesOneDefinitionPlanWithIndependentSelects()
    {
        var plan = Prepare("sql_steps", "f", """
            CREATE FUNCTION routine_lab.sql_steps(p_customer integer) RETURNS SETOF integer LANGUAGE sql AS $body$
            -- First SELECT deliberately remains a separate statement.
            SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            -- This comment and the final SELECT must survive reinsertion.
            SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('new', 'new');
            $body$;
            """);

        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));
        Assert.Equal(2, plan.Changes.Count);
        Assert.Equal(new[] { 1, 2 }, plan.Changes.Select(change => change.Number));
        Assert.Contains("-- First SELECT deliberately remains a separate statement.", plan.ReplacementDefinition);
        Assert.Contains("-- This comment and the final SELECT must survive reinsertion.", plan.ReplacementDefinition);
        Assert.All(plan.Changes, change => Assert.Contains("p_customer", change.SuggestedSql));
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void PlpgsqlIfLoopAndSelectIntoKeepControlFlowAndVariableBindings()
    {
        const string definition = """
            CREATE FUNCTION routine_lab.total(p_customer integer, p_enabled boolean) RETURNS numeric LANGUAGE plpgsql STABLE AS $body$
            DECLARE v_order record; v_amount numeric; v_total numeric := 0;
            BEGIN
                -- Untouched control flow, locals and output.
                IF NOT p_enabled THEN RETURN v_total; END IF;
                FOR v_order IN
                    SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid')
                LOOP
                    SELECT coalesce(sum(i.amount), 0) INTO STRICT v_amount FROM routine_lab.items i
                    WHERE i.order_id = v_order.id AND i.status IN ('paid', 'paid');
                    v_total := v_total + v_amount;
                END LOOP;
                RETURN v_total;
            END;
            $body$;
            """;
        var plan = Prepare("total", "f", definition);

        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));
        Assert.Equal("plpgsql", plan.Language);
        Assert.Equal(2, plan.Parameters.Count);
        Assert.Equal(2, plan.Changes.Count);
        Assert.Contains(plan.Changes, change => change.Context == "Ciklus lekérdezése");
        Assert.Contains(plan.Changes, change => change.Context == "Változóba olvasott lekérdezés");
        Assert.Contains("-- Untouched control flow, locals and output.", plan.ReplacementDefinition);
        Assert.Contains("IF NOT p_enabled THEN RETURN v_total; END IF;", plan.ReplacementDefinition);
        Assert.Contains("INTO STRICT v_amount", plan.ReplacementDefinition);
        Assert.Contains("v_total := v_total + v_amount;", plan.ReplacementDefinition);
        Assert.Contains("p_customer", plan.Changes[0].SuggestedSql);
        Assert.Contains("v_order.id", plan.Changes[1].SuggestedSql);
        Assert.All(plan.Changes, change => Assert.DoesNotContain("$100000", change.SuggestedSql));
        Assert.True(plan.Changes[0].CanTest);
        Assert.False(plan.Changes[1].CanTest);
        Assert.False(string.IsNullOrWhiteSpace(plan.Changes[1].TestBlockReason));
        Assert.DoesNotContain("$100000", plan.ReplacementDefinition);
        Assert.DoesNotContain("'paid', 'paid'", plan.ReplacementDefinition);
        RoutineOptimizationPlanner.ValidateUpdate(plan.Update);
    }

    [Fact]
    public void TamperedWholeRoutineReplacementCannotPassUpdateValidation()
    {
        var plan = Prepare("read_ids", "f", """
            CREATE FUNCTION routine_lab.read_ids(p_customer integer) RETURNS SETOF integer LANGUAGE plpgsql STABLE AS $body$
            BEGIN
                RETURN QUERY SELECT o.id FROM routine_lab.orders o WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);
        Assert.True(plan.HasChanges, string.Join(" ", plan.Notices));
        string tampered = plan.ReplacementDefinition.Replace("SELECT o.id", "SELECT o.id + 100", StringComparison.Ordinal);
        Assert.NotEqual(plan.ReplacementDefinition, tampered);

        Assert.Throws<InvalidOperationException>(() => RoutineOptimizationPlanner.ValidateUpdate(plan.Update with { ReplacementDefinition = tampered }));
    }

    [Theory]
    [InlineData("p_customer := p_customer + 1;")]
    [InlineData("p_customer = p_customer + 1;")]
    [InlineData("FOREACH p_customer IN ARRAY ARRAY[1, 2] LOOP NULL; END LOOP;")]
    [InlineData("FOR p_customer IN SELECT 1 LOOP NULL; END LOOP;")]
    [InlineData("SELECT 2 INTO p_customer;")]
    [InlineData("GET DIAGNOSTICS p_customer = ROW_COUNT;")]
    [InlineData("FOR p_customer IN 1..3 LOOP NULL; END LOOP;")]
    public void ReassignedInputCannotBeMeasuredUsingInitialArgument(string mutation)
    {
        var plan = Prepare("changed_input", "f", $$"""
            CREATE FUNCTION routine_lab.changed_input(p_customer integer) RETURNS SETOF integer LANGUAGE plpgsql AS $body$
            BEGIN
                {{mutation}}
                RETURN QUERY SELECT o.id FROM routine_lab.orders o
                WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);

        Assert.True(plan.HasChanges, string.Join(" ", plan.Notices));
        var change = Assert.Single(plan.Changes);
        Assert.False(change.CanTest);
        Assert.False(plan.CanTest);
        Assert.False(string.IsNullOrWhiteSpace(change.TestBlockReason));
        Assert.Contains(mutation, plan.ReplacementDefinition);
    }

    [Theory]
    [InlineData("SELECT conflicting_input.id FROM routine_lab.orders AS conflicting_input WHERE conflicting_input.p_customer = 1 AND conflicting_input.status IN ('paid', 'paid')")]
    [InlineData("WITH q AS (SELECT o.id AS p_customer, o.status FROM routine_lab.orders o) SELECT p_customer FROM q WHERE p_customer > 0 AND q.status IN ('paid', 'paid')")]
    public void ParameterNamesConflictingWithQueryAliasesAreNotMeasured(string sql)
    {
        var plan = Prepare("conflicting_input", "f", $"CREATE FUNCTION routine_lab.conflicting_input(p_customer integer) RETURNS SETOF integer LANGUAGE plpgsql AS $$BEGIN RETURN QUERY {sql}; END;$$");
        var change = Assert.Single(plan.Changes);
        Assert.False(change.CanTest);
        Assert.False(string.IsNullOrWhiteSpace(change.TestBlockReason));
    }

    [Fact]
    public void InoutParameterCannotBeAssumedToKeepItsInputValue()
    {
        var plan = Prepare("inout_input", "p", """
            CREATE PROCEDURE routine_lab.inout_input(INOUT p_customer integer) LANGUAGE plpgsql AS $body$
            BEGIN
                PERFORM o.id FROM routine_lab.orders o
                WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);

        var change = Assert.Single(plan.Changes);
        Assert.False(change.CanTest);
        Assert.False(plan.CanTest);
        Assert.False(string.IsNullOrWhiteSpace(change.TestBlockReason));
    }

    [Fact]
    public void QualifiedRoutineInputRemainsSymbolicAndMeasurable()
    {
        var plan = Prepare("qualified_input", "f", """
            CREATE FUNCTION routine_lab.qualified_input(p_customer integer) RETURNS SETOF integer LANGUAGE plpgsql STABLE AS $body$
            BEGIN
                RETURN QUERY SELECT o.id FROM routine_lab.orders o
                WHERE o.customer_id = qualified_input.p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);

        var change = Assert.Single(plan.Changes);
        Assert.True(change.CanTest, change.TestBlockReason);
        Assert.True(plan.CanTest);
        Assert.Contains("qualified_input.p_customer", change.SuggestedSql);
        Assert.Contains("qualified_input.p_customer", plan.ReplacementDefinition);
    }

    [Fact]
    public void LocalShadowOfInputCannotBeMeasuredAsTheInputParameter()
    {
        var plan = Prepare("shadowed_input", "f", """
            CREATE FUNCTION routine_lab.shadowed_input(p_customer integer) RETURNS SETOF integer LANGUAGE plpgsql AS $body$
            BEGIN
                DECLARE p_customer integer := 42;
                BEGIN
                    RETURN QUERY SELECT o.id FROM routine_lab.orders o
                    WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
                END;
            END;
            $body$;
            """);

        var change = Assert.Single(plan.Changes);
        Assert.False(change.CanTest);
        Assert.False(plan.CanTest);
        Assert.False(string.IsNullOrWhiteSpace(change.TestBlockReason));
    }

    [Fact]
    public void WriteToAnotherTableDoesNotPreventIndependentSelectMeasurement()
    {
        var plan = Prepare("writes_elsewhere", "p", """
            CREATE PROCEDURE routine_lab.writes_elsewhere(p_customer integer) LANGUAGE plpgsql AS $body$
            BEGIN
                UPDATE routine_lab.audit SET amount = 0;
                PERFORM o.id FROM routine_lab.orders o
                WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);

        var change = Assert.Single(plan.Changes);
        Assert.True(change.CanTest, change.TestBlockReason);
        Assert.True(plan.CanTest);
        Assert.Contains("UPDATE routine_lab.audit SET amount = 0;", plan.ReplacementDefinition);
    }

    [Fact]
    public void SelectDependingOnRoutineWriteIsNotMeasuredAgainstUnmodifiedTable()
    {
        var plan = Prepare("writes_same", "p", """
            CREATE PROCEDURE routine_lab.writes_same(p_customer integer) LANGUAGE plpgsql AS $body$
            BEGIN
                UPDATE routine_lab.orders SET status = 'paid';
                PERFORM o.id FROM routine_lab.orders o
                WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
            END;
            $body$;
            """);

        var change = Assert.Single(plan.Changes);
        Assert.False(change.CanTest);
        Assert.False(plan.CanTest);
        Assert.False(string.IsNullOrWhiteSpace(change.TestBlockReason));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task RoutineMeasurementRejectsNonstandardPairCountBeforeOpeningConnection(int pairs)
    {
        var service = new RoutineOptimizationService();
        var plan = Prepare("sample", "f", """
            CREATE FUNCTION routine_lab.sample() RETURNS SETOF integer LANGUAGE sql AS $$
            SELECT id FROM routine_lab.items WHERE id IN (1)
            $$;
            """);
        Assert.True(plan.HasChanges);

        var error = await Assert.ThrowsAsync<ArgumentException>(() => service.TestAsync(plan,
            [new("Próba", [])], pairs, new() { Host = "unavailable.invalid", Database = "unused", Username = "unused", Schema = "routine_lab" }, ""));

        Assert.Equal("measurementPairs", error.ParamName);
    }

    [PostgreSqlMetadataFact]
    public async Task ExtractedSelectsRunOnSelectedDatabaseWithoutCallingRoutineAndSuccessfulReportIsConsumedOnce()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        Assert.True(plan.CanTest, string.Join(" ", plan.Notices));
        Assert.Equal(2, plan.Changes.Count);

        var report = await service.TestAsync(plan, [new("Customer 1", ["1", "true"]), new("Customer 2", ["2", "false"])],
            5, f.Options, f.Password);

        Assert.True(report.CanApply, Describe(report));
        Assert.Equal(4, report.Cases.Count);
        Assert.Equal(new[] { 1, 2 }, report.Cases.Select(result => result.SqlNumber).Distinct().Order());
        Assert.All(report.Cases, result =>
        {
            Assert.NotNull(result.Execution);
            Assert.False(string.IsNullOrWhiteSpace(result.Execution!.OriginalPlanJson));
            Assert.False(string.IsNullOrWhiteSpace(result.Execution.SuggestedPlanJson));
            Assert.DoesNotContain("$100000", result.OriginalSql);
            Assert.DoesNotContain("p_customer", result.SuggestedSql);
            Assert.DoesNotContain("RAISE", result.OriginalSql);
        });
        Assert.Equal(f.OriginalDefinition, await f.Definition());
        Assert.Equal(f.Baseline, await f.Rows());
        // A rutin meghívása hibát dobna; a sikeres jelentés igazolja, hogy csak a SELECT-ek futottak.
        Assert.Contains("RAISE EXCEPTION 'The routine must never be invoked'", f.OriginalDefinition);

        await service.ApplyAsync(plan, report, f.Options, f.Password);

        string applied = await f.Definition();
        Assert.True(RoutineOptimizationPlanner.DefinitionsMatch(applied, plan.ReplacementDefinition));
        Assert.Contains("-- Keep this comment and both branches.", applied);
        Assert.Contains("IF p_paid THEN", applied);
        Assert.Contains("RAISE EXCEPTION 'The routine must never be invoked'", applied);
        Assert.Contains("RETURNS TABLE(order_id integer, amount numeric)", applied);
        Assert.Contains("STABLE", applied);
        Assert.Contains("p_customer", applied);
        Assert.DoesNotContain("'paid', 'paid'", applied);
        Assert.DoesNotContain("'new', 'new'", applied);
        Assert.Equal(f.Baseline, await f.Rows());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report, f.Options, f.Password));
        Assert.Equal(applied, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task ChangedSourceDefinitionBlocksTestingAndCannotBeOverwritten()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        string changed = f.OriginalDefinition.Replace("-- Keep this comment and both branches.", "-- Someone edited this routine.", StringComparison.Ordinal);
        await f.Execute(changed);
        string current = await f.Definition();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.TestAsync(plan, [new("Paid rows", ["1", "true"])],
            5, f.Options, f.Password));

        Assert.Contains("megváltozott", exception.Message);
        Assert.Equal(current, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task ChangedSourceAfterSuccessfulSelectChecksBlocksApply()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        var report = await service.TestAsync(plan, [new("Paid rows", ["1", "true"])], 5, f.Options, f.Password);
        Assert.True(report.CanApply, Describe(report));
        await f.Execute(f.OriginalDefinition.Replace("-- Keep this comment and both branches.", "-- Edited after test.", StringComparison.Ordinal));
        string current = await f.Definition();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report, f.Options, f.Password));

        Assert.Contains("megváltozott", exception.Message);
        Assert.Equal(current, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task CopiedReportOtherServiceAndDifferentConnectionCannotAuthorizeApply()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        var report = await service.TestAsync(plan, [new("Paid rows", ["1", "true"])], 5, f.Options, f.Password);
        Assert.True(report.CanApply, Describe(report));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report with { }, f.Options, f.Password));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new RoutineOptimizationService().ApplyAsync(plan, report, f.Options, f.Password));
        var other = f.Options.Copy();
        other.Schema = "another_schema";
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report, other, f.Password));
        Assert.Equal(f.OriginalDefinition, await f.Definition());
        Assert.Equal(f.Baseline, await f.Rows());
    }

    [PostgreSqlMetadataFact]
    public async Task LocalDependentSelectIsSkippedAndCannotAuthorizeWholeDefinitionApply()
    {
        await using var f = await PipelineFixture.Create();
        await f.Execute($$"""
            CREATE OR REPLACE FUNCTION {{f.Schema}}.report(p_customer integer, p_paid boolean)
            RETURNS TABLE(order_id integer, amount numeric) LANGUAGE plpgsql STABLE AS $body$
            DECLARE v_customer integer := p_customer;
            BEGIN
                RETURN QUERY SELECT o.id, o.amount FROM {{f.Schema}}.orders o
                WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid');
                RETURN QUERY SELECT o.id, o.amount FROM {{f.Schema}}.orders o
                WHERE o.customer_id = v_customer AND o.status IN ('new', 'new');
            END;
            $body$;
            """);
        var service = new RoutineOptimizationService();
        string current = await f.Definition();
        var plan = service.Prepare(new(f.Routine, current));
        Assert.Equal(2, plan.Changes.Count);
        Assert.True(plan.CanTest);
        Assert.True(plan.Changes[0].CanTest);
        Assert.False(plan.Changes[1].CanTest);

        var report = await service.TestAsync(plan, [new("One customer", ["1", "true"])], 5, f.Options, f.Password);

        Assert.False(report.CanApply);
        Assert.Equal(2, report.Cases.Count);
        Assert.NotNull(report.Cases.Single(result => result.SqlNumber == 1).Execution);
        Assert.Null(report.Cases.Single(result => result.SqlNumber == 2).Execution);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report, f.Options, f.Password));
        Assert.Equal(current, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task EmptyMeasurementsNeedNonEmptyCoverageBeforeTheyCanAuthorizeApply()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        var empty = await service.TestAsync(plan, [new("No customer", ["999", "true"])], 5, f.Options, f.Password);

        Assert.True(empty.Completed);
        Assert.True(empty.NeedsNonEmptyCase);
        Assert.False(empty.CanApply);
        Assert.Contains("2 ellenőrzésnél mindkét SELECT 0 sort adott vissza", empty.Message);
        Assert.DoesNotContain("nem sikerült", empty.Message);
        Assert.DoesNotContain("tesztérték", empty.Message);
        Assert.All(empty.Cases, row =>
        {
            Assert.True(row.ResultCheck.BothEmpty);
            Assert.True(row.ResultsMatch);
            Assert.False(row.Verified);
            Assert.DoesNotContain("%", row.Message);
            Assert.Contains("0 sort adott vissza", row.Message);
            Assert.DoesNotContain("tesztérték", row.Message);
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, empty, f.Options, f.Password));
        Assert.Equal(f.OriginalDefinition, await f.Definition());
        Assert.Equal(f.Baseline, await f.Rows());

        var covered = await service.TestAsync(plan,
            [new("No customer", ["999", "true"]), new("Existing customer", ["1", "true"])], 5, f.Options, f.Password);

        Assert.True(covered.CanApply, Describe(covered));
        Assert.False(covered.NeedsNonEmptyCase);
        Assert.Equal(2, covered.Cases.Count(row => row.ResultCheck.BothEmpty));
        Assert.Equal(2, covered.Cases.Count(row => row.Verified));
        Assert.Contains("2 ellenőrzésnél a nem üres eredmények egyeznek", covered.Message);
        Assert.Contains("2 ellenőrzésnél mindkét SELECT 0 sort adott vissza", covered.Message);
        await service.ApplyAsync(plan, covered, f.Options, f.Password);
        Assert.True(RoutineOptimizationPlanner.DefinitionsMatch(await f.Definition(), plan.ReplacementDefinition));
        Assert.Equal(f.Baseline, await f.Rows());
    }

    [PostgreSqlMetadataFact]
    public async Task EmptyParameterlessRoutineReportsZeroRowsWithoutAskingForParameters()
    {
        await using var f = await PipelineFixture.Create();
        await f.Execute($$"""
            CREATE FUNCTION {{f.Schema}}.empty_report() RETURNS TABLE(order_id integer, amount numeric)
            LANGUAGE sql STABLE AS $body$
                SELECT o.id, o.amount FROM {{f.Schema}}.orders o
                WHERE o.id < 0 AND o.status IN ('paid', 'paid');
            $body$;
            """);
        var catalog = new PostgreSqlRoutineCatalogService();
        var routine = Assert.Single(await catalog.SearchAsync(f.Options, f.Password, "empty_report", f.Schema));
        string definition = (await catalog.GetDefinitionAsync(f.Options, f.Password, routine))!;
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(routine, definition));
        Assert.Empty(plan.Parameters);

        var report = await service.TestAsync(plan, [new("Próba", [])], 5, f.Options, f.Password);

        Assert.True(report.Completed);
        Assert.True(report.NeedsNonEmptyCase);
        Assert.False(report.CanApply);
        var result = Assert.Single(report.Cases);
        Assert.True(result.ResultsMatch);
        Assert.True(result.ResultCheck.BothEmpty);
        Assert.Contains("mindkét SELECT 0 sort adott vissza", report.Message);
        Assert.DoesNotContain("nem sikerült", report.Message);
        Assert.DoesNotContain("tesztérték", report.Message);
        Assert.DoesNotContain("tesztérték", result.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report, f.Options, f.Password));
        Assert.Equal(definition, await catalog.GetDefinitionAsync(f.Options, f.Password, routine));
        Assert.Equal(f.Baseline, await f.Rows());
    }

    [PostgreSqlMetadataFact]
    public async Task WarmupFailurePreservesCompletedComparisonButCannotAuthorizeApply()
    {
        await using var f = await PipelineFixture.Create();
        var check = new QueryResultCheck(ResultCheckStatus.MatchingRows, "A sorok megegyeznek.", 2, 2);
        const string message = "Az eredeti SELECT bemelegítése időkorlát miatt leállt.";
        var failure = new RewriteExecutionException(new DatabaseOperationException(message, "57014", true, new TimeoutException()), check);
        var service = new RoutineOptimizationService(execution: new FailedMeasurement(failure));
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));

        var report = await service.TestAsync(plan, [new("Próba", ["1", "true"])], 5, f.Options, f.Password);

        Assert.False(report.Completed);
        Assert.False(report.CanApply);
        Assert.All(report.Cases, row =>
        {
            Assert.Same(check, row.ResultCheck);
            Assert.True(row.ResultsMatch);
            Assert.False(row.Verified);
            Assert.Equal(message, row.Message);
            Assert.Null(row.Benchmark);
            Assert.Null(row.Execution);
        });
        Assert.StartsWith($"0/{report.Cases.Count} SELECT-mérés elkészült; {report.Cases.Count} ellenőrzésnél a nem üres eredmények egyeznek", report.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyAsync(plan, report, f.Options, f.Password));
        Assert.Equal(f.OriginalDefinition, await f.Definition());
        Assert.Equal(f.Baseline, await f.Rows());
    }

    private sealed class FailedMeasurement(RewriteExecutionException failure) : IRewriteExecutionService
    {
        public Task<RewriteExecutionReport> RunMeasuredAsync(DatabaseConnectionOptions options, string password, string originalSql,
            string suggestedSql, int measurementPairs, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
            => Task.FromException<RewriteExecutionReport>(failure);
    }

    [PostgreSqlMetadataFact]
    public async Task ArgumentSqlIsNeverExecutedAsASecondStatement()
    {
        await using var f = await PipelineFixture.Create();
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(f.Routine, f.OriginalDefinition));
        await Assert.ThrowsAsync<FormatException>(() => service.TestAsync(plan,
            [new("Invalid input", [$"1; DELETE FROM {f.Schema}.orders", "true"])], 5, f.Options, f.Password));
        Assert.Equal(f.Baseline, await f.Rows());
        Assert.Equal(f.OriginalDefinition, await f.Definition());
    }

    private static RoutineOptimizationPlan Prepare(string name, string kind, string definition) =>
        new RoutineOptimizationPlanner().Prepare(new(new(42, "routine_lab", name, kind, ""), definition));
    private static string Describe(RoutineTestReport report) => report.Message + " " + string.Join(" | ", report.Cases.Select(result => result.Name + ": " + result.Message));

    private sealed class PipelineFixture(NpgsqlConnection connection, DatabaseConnectionOptions options, string password, string schema) : IAsyncDisposable
    {
        public DatabaseConnectionOptions Options => options;
        public string Password => password;
        public string Schema => schema;
        public DatabaseRoutine Routine { get; private set; } = null!;
        public string OriginalDefinition { get; private set; } = "";
        public string Baseline { get; private set; } = "";
        public Task Execute(string sql) => connection.ExecuteTestSqlAsync(sql);
        public async Task<string> Definition()
        {
            await using var command = new NpgsqlCommand("SELECT pg_catalog.pg_get_functiondef(p.oid) FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = @schema AND p.proname = 'report'", connection);
            command.Parameters.AddWithValue("schema", schema);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        public async Task<string> Rows()
        {
            await using var command = new NpgsqlCommand($"SELECT jsonb_agg(to_jsonb(o) ORDER BY o.id)::text FROM {schema}.orders o", connection);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        public static async Task<PipelineFixture> Create()
        {
            var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!) { Pooling = false };
            string schema = "routine_pipe_" + Guid.NewGuid().ToString("N");
            var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            var options = new DatabaseConnectionOptions
            {
                Host = builder.Host!,
                Port = builder.Port,
                Database = builder.Database!,
                Username = builder.Username!,
                Schema = schema,
                TlsMode = DatabaseTlsMode.Disable
            };
            var fixture = new PipelineFixture(connection, options, builder.Password ?? "", schema);
            try
            {
                await fixture.Execute($$"""
                    CREATE SCHEMA {{schema}};
                    CREATE TABLE {{schema}}.orders(id integer PRIMARY KEY, customer_id integer, amount numeric, status text);
                    INSERT INTO {{schema}}.orders VALUES (1, 1, 10, 'paid'), (2, 1, 7, 'new'), (3, 2, 8, 'paid'), (4, 2, 9, 'new');
                    CREATE FUNCTION {{schema}}.report(p_customer integer, p_paid boolean)
                    RETURNS TABLE(order_id integer, amount numeric) LANGUAGE plpgsql STABLE AS $body$
                    BEGIN
                        -- Keep this comment and both branches.
                        RAISE EXCEPTION 'The routine must never be invoked';
                        IF p_paid THEN
                            RETURN QUERY SELECT o.id, o.amount FROM {{schema}}.orders o
                            WHERE o.customer_id = p_customer AND o.status IN ('paid', 'paid') ORDER BY o.id;
                        ELSE
                            RETURN QUERY SELECT o.id, o.amount FROM {{schema}}.orders o
                            WHERE o.customer_id = p_customer AND o.status IN ('new', 'new') ORDER BY o.id;
                        END IF;
                    END;
                    $body$;
                    """);
                fixture.Routine = Assert.Single((await new PostgreSqlRoutineCatalogService().SearchAsync(fixture.Options, fixture.Password, "report", schema))
                    .Where(routine => routine.Name == "report"));
                fixture.OriginalDefinition = await fixture.Definition();
                fixture.Baseline = await fixture.Rows();
                return fixture;
            }
            catch { await fixture.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync()
        {
            try { await Execute($"DROP SCHEMA IF EXISTS {schema} CASCADE"); }
            finally { await connection.DisposeAsync(); }
        }
    }
}
