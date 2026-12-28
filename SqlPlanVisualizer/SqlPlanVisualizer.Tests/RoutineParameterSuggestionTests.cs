using Npgsql;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests;

public sealed class RoutineParameterSuggestionTests
{
    [PostgreSqlMetadataFact]
    public async Task ValuesComeFromMatchingRowsAndTheRoutineIsNeverInvoked()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_customer integer", $"SELECT o.id FROM {f.Schema}.orders o WHERE o.customer_id=p_customer AND o.status IN ('paid','paid')");
        Assert.True(plan.CanTest, plan.TestBlockReason);
        var current = new[] { "999999" };

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, current, f.Options, f.Password);

        Assert.Single(suggestions.Cases);
        Assert.Equal("999999", current[0]);
        Assert.All(suggestions.Cases, candidate =>
        {
            Assert.Single(candidate.Arguments);
            Assert.DoesNotContain("999999", candidate.Arguments);
        });
        Assert.Equal("", suggestions.Message);
        await f.AssertCandidatesReturnRows(plan, suggestions);
        Assert.Equal(plan.Source.Definition, await f.Definition());
        Assert.Equal(4L, await f.RowCount());
        Assert.Contains("The routine must never be invoked", plan.Source.Definition);
    }

    [PostgreSqlMetadataFact]
    public async Task NonRecursiveCteSamplesTheSameNamedPhysicalTable()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_customer integer", "WITH orders AS (SELECT o.id FROM orders o WHERE o.customer_id=p_customer AND o.status IN ('paid','paid')) SELECT id FROM orders");
        Assert.True(plan.CanTest, plan.TestBlockReason);
        var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);
        Assert.Single(suggestions.Cases);
        await f.AssertCandidatesReturnRows(plan, suggestions);
        Assert.Equal(plan.Source.Definition, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task DateRangeUsesDatesPresentInTheTable()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_from date, p_to date", $"SELECT o.id FROM {f.Schema}.orders o WHERE date(o.ordered_at) BETWEEN p_from AND p_to AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["'1900-01-01'", "'1900-01-02'"], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate => Assert.Equal(2, candidate.Arguments.Count));
        Assert.DoesNotContain(suggestions.Cases, candidate => candidate.Arguments.Any(value => value.Contains("1900")));
        await f.AssertCandidatesReturnRows(plan, suggestions);
        Assert.Equal(plan.Source.Definition, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task SavedGuardedDateRoutineGetsRealTestValuesAndMeasuresOnlyTheMigratedSelect()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_day date", $"""
            SELECT o.id FROM {f.Schema}.orders o
            WHERE CASE WHEN p_day::pg_catalog.date BETWEEN DATE '0001-01-01' AND DATE '9998-12-31'
                THEN o.ordered_at >= GREATEST(DATE '0001-01-01', LEAST(p_day::pg_catalog.date, DATE '9998-12-31'))
                 AND o.ordered_at < (GREATEST(DATE '0001-01-01', LEAST(p_day::pg_catalog.date, DATE '9998-12-31')) + 1)
                ELSE o.ordered_at::date = p_day::date END
              AND o.status = 'paid'
            """);
        Assert.True(plan.CanTest, plan.TestBlockReason);
        Assert.Equal("DATE_CAST_RANGE_REWRITE", Assert.Single(plan.Changes).Suggestion.RuleId);
        Assert.Contains("CASE", plan.Source.Definition);
        Assert.DoesNotContain("CASE", plan.ReplacementDefinition);
        var current = new[] { "'1900-01-01'" };

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, current, f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.Equal("'1900-01-01'", current[0]);
        Assert.All(suggestions.Cases, candidate =>
        {
            Assert.Contains(candidate.Arguments.Single(), new[] { "'2024-02-29'", "'2023-08-03'" });
        });
        var report = await f.Service.TestAsync(plan,
            suggestions.Cases.Select(candidate => new RoutineTestCase(candidate.Name, candidate.Arguments)).ToArray(), 5, f.Options, f.Password);
        Assert.True(report.CanApply, report.Message);
        Assert.All(report.Cases, row =>
        {
            Assert.Equal(ResultCheckStatus.MatchingRows, row.ResultCheck.Status);
            Assert.True(row.ResultCheck.OriginalRows > 0);
            Assert.NotNull(row.Execution);
        });
        Assert.Equal(plan.Source.Definition, await f.Definition());
        Assert.Equal(4L, await f.RowCount());
        Assert.Contains("The routine must never be invoked", plan.Source.Definition);
    }

    [PostgreSqlMetadataFact]
    public async Task YearParameterComesFromAnExistingTimestamp()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_year integer", $"SELECT o.id FROM {f.Schema}.orders o WHERE extract(year FROM o.ordered_at)=p_year AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["1900"], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate => Assert.Contains(candidate.Arguments.Single(), new[] { "2023", "2024" }));
        await f.AssertCandidatesReturnRows(plan, suggestions);
    }

    [PostgreSqlMetadataFact]
    public async Task SavedGuardedYearRoutineStillGetsDataSamplesAfterSimplification()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_year integer", $"""
            SELECT o.id FROM {f.Schema}.orders o
            WHERE CASE WHEN p_year::int BETWEEN 1 AND 9998
                THEN o.ordered_at >= pg_catalog.make_date(greatest(1, least(p_year::int, 9998)), 1, 1)
                 AND o.ordered_at < pg_catalog.make_date(greatest(1, least(p_year::int, 9998)) + 1, 1, 1)
                ELSE extract(year FROM o.ordered_at) = p_year::int END
              AND o.status = 'paid'
            """);
        Assert.Equal("YEAR_RANGE_REWRITE", Assert.Single(plan.Changes).Suggestion.RuleId);
        Assert.DoesNotContain("CASE", plan.ReplacementDefinition);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate => Assert.Contains(candidate.Arguments.Single(), new[] { "2023", "2024" }));
        await f.AssertCandidatesReturnRows(plan, suggestions);
        Assert.Equal(plan.Source.Definition, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task TruncatedMonthParameterUsesTheMatchingMonthBoundary()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_month timestamp", $"SELECT o.id FROM {f.Schema}.orders o WHERE date_trunc('month',o.ordered_at)=p_month AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["'1900-01-15 12:00:00'"], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        await f.AssertCandidatesReturnRows(plan, suggestions);
    }

    [PostgreSqlMetadataFact]
    public async Task UnmappedManualValueIsPreservedButAMissingValueIsNotGuessed()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_customer integer, p_floor numeric", $"SELECT o.id FROM {f.Schema}.orders o WHERE o.customer_id=p_customer AND o.amount > p_floor * 2 AND o.status IN ('paid','paid')");

        var filled = await f.Service.SuggestTestCasesAsync(plan, ["999999", "0"], f.Options, f.Password);
        var missing = await f.Service.SuggestTestCasesAsync(plan, ["999999", ""], f.Options, f.Password);

        Assert.NotEmpty(filled.Cases);
        Assert.All(filled.Cases, candidate => Assert.Equal("0", candidate.Arguments[1]));
        await f.AssertCandidatesReturnRows(plan, filled);
        Assert.Empty(missing.Cases);
        Assert.False(string.IsNullOrWhiteSpace(missing.Message));
    }

    [PostgreSqlMetadataFact]
    public async Task CorrelatedDateScopesAndCountryUseDataAndDeclaredDefaults()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_from date, p_to date, p_country text DEFAULT 'HU', p_limit integer DEFAULT 100", $"""
            SELECT c.id FROM {f.Schema}.customers c
            WHERE lower(c.country)=lower(p_country)
              AND c.id IN (SELECT o.customer_id FROM {f.Schema}.orders o
                  WHERE date(o.ordered_at) BETWEEN p_from AND p_to AND o.status IN ('paid','paid'))
              AND (SELECT count(*) FROM {f.Schema}.orders oc WHERE oc.customer_id=c.id
                  AND date(oc.ordered_at) BETWEEN p_from AND p_to)>0
            LIMIT p_limit
            """);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", "", "", ""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate =>
        {
            Assert.Equal(candidate.Arguments[0], candidate.Arguments[1]);
            Assert.Contains(candidate.Arguments[2], new[] { "'HU'", "'DE'" });
            Assert.Equal("100", candidate.Arguments[3]);
        });
    }

    [PostgreSqlMetadataFact]
    public async Task YearWithinCteUsesExistingDataAndLiteralDefaults()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_year integer, p_floor numeric DEFAULT 0, p_limit integer DEFAULT 100", $"""
            WITH sales AS (SELECT o.id, o.amount FROM {f.Schema}.orders o
                WHERE extract(year FROM o.ordered_at)=p_year AND o.status IN ('paid','paid'))
            SELECT s.id FROM sales s WHERE s.amount>p_floor*2 LIMIT p_limit
            """);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", "", ""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate => Assert.Equal("0", candidate.Arguments[1]));
        await f.AssertCandidatesReturnRows(plan, suggestions);
    }

    [PostgreSqlMetadataFact]
    public async Task GroupedReportWithCorrelatedAggregatesUsesTheYearAndDeclaredThresholds()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"CREATE TABLE {f.Schema}.reviews(customer_id integer, rating numeric); INSERT INTO {f.Schema}.reviews VALUES (10,4),(10,5),(20,3)");
        var plan = await f.Report("p_year integer, p_min_revenue numeric DEFAULT 0, p_min_rating numeric DEFAULT 0, p_limit integer DEFAULT 200", $"""
            WITH sales AS MATERIALIZED (
                SELECT o.customer_id, o.id, o.amount FROM {f.Schema}.orders o
                WHERE extract(year FROM o.ordered_at)=p_year AND o.status NOT IN ('cancelled','returned')
            )
            SELECT DISTINCT c.id, coalesce(sum(s.amount),0)::numeric AS revenue,
                (SELECT avg(r.rating)::numeric FROM {f.Schema}.reviews r WHERE r.customer_id=c.id) AS average_rating,
                (SELECT count(*) FROM {f.Schema}.reviews rc WHERE rc.customer_id=c.id) AS review_count
            FROM {f.Schema}.customers c LEFT JOIN sales s ON s.customer_id=c.id
            WHERE coalesce((SELECT avg(rf.rating)::numeric FROM {f.Schema}.reviews rf WHERE rf.customer_id=c.id),0)>=p_min_rating
            GROUP BY c.id HAVING coalesce(sum(s.amount),0)>=p_min_revenue
            ORDER BY 2 DESC, 1 LIMIT p_limit
            """);
        Assert.True(plan.CanTest, plan.TestBlockReason);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", "", "", ""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate =>
        {
            Assert.Contains(candidate.Arguments[0], new[] { "2023", "2024" });
            Assert.Equal(new[] { "0", "0", "200" }, candidate.Arguments.Skip(1));
        });
        await f.AssertCandidatesReturnRows(plan, suggestions);
        Assert.Equal(plan.Source.Definition, await f.Definition());
        Assert.Equal(4L, await f.RowCount());
    }

    [PostgreSqlMetadataFact]
    public async Task FailedSampleReportsTheConversionCauseAndTheParameterThatNeedsAManualValue()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"UPDATE {f.Schema}.orders SET amount=1000000000000000000000000000000");
        var plan = await f.Report("p_amount integer", $"SELECT o.id FROM {f.Schema}.orders o WHERE o.amount=p_amount AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);

        Assert.Empty(suggestions.Cases);
        Assert.Contains("p_amount", suggestions.Message);
        Assert.Contains("Adatmintavétel", suggestions.Message);
        Assert.Contains("nem fér el", suggestions.Message);
        Assert.Equal(plan.Source.Definition, await f.Definition());
        Assert.Equal(4L, await f.RowCount());
    }

    [PostgreSqlMetadataFact]
    public Task QuotedTextFromDataStaysOneLiteralAndCannotBecomeSql() =>
        AssertEscapedText(f => $"O'Brien'; DELETE FROM {f.Schema}.orders; --", value => Assert.Contains("O''Brien", value));

    [PostgreSqlMetadataFact]
    public Task BackslashesAndQuotesFromDataRemainOneTextValue() =>
        AssertEscapedText(f => $@"C:\work\O'Brien'; DELETE FROM {f.Schema}.orders; --", value => Assert.StartsWith("E'", value));

    private static async Task AssertEscapedText(Func<Fixture, string> name, Action<string> assertLiteral)
    {
        await using var f = await Fixture.Create();
        await f.InsertCustomer(40, name(f));
        await f.Execute($"INSERT INTO {f.Schema}.orders VALUES (5,40,'2024-06-01',23,'paid')");
        var plan = await f.Report("p_name text", $"SELECT o.id FROM {f.Schema}.orders o JOIN {f.Schema}.customers c ON c.id=o.customer_id WHERE c.name=p_name AND c.id=40 AND o.status IN ('paid','paid')");
        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["'missing'"], f.Options, f.Password);
        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate => assertLiteral(candidate.Arguments[0]));
        await f.AssertCandidatesReturnRows(plan, suggestions);
        Assert.Equal(5L, await f.RowCount());
        Assert.Equal(plan.Source.Definition, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task LikeAndIlikePatternsUseTheRelatedTextColumn()
    {
        foreach (var (operation, pattern) in new[]
        {
            ("LIKE", "p_note_fragment"),
            ("ILIKE", "p_note_fragment"),
            ("LIKE", "'%' || p_note_fragment || '%'"),
            ("ILIKE", "p_note_fragment || '%'"),
            ("LIKE", "'%' || p_note_fragment"),
            ("ILIKE", "'%'::text || p_note_fragment::text || '%'::text")
        })
        {
            await using var f = await Fixture.Create();
            var plan = await f.Report("p_note_fragment text", $"SELECT c.id FROM {f.Schema}.customers c WHERE c.name {operation} {pattern} AND c.id IN (10,10)");

            var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);

            Assert.Equal("'Anna'", Assert.Single(suggestions.Cases).Arguments.Single());
            await f.AssertCandidatesReturnRows(plan, suggestions);
            Assert.Equal(plan.Source.Definition, await f.Definition());
        }
    }

    [PostgreSqlMetadataFact]
    public async Task OptionalNullTextFilterStillGetsADataSample()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_note_fragment varchar DEFAULT NULL", $"""
            SELECT c.id FROM {f.Schema}.customers c
            WHERE (p_note_fragment IS NULL OR c.name ILIKE '%' || p_note_fragment || '%')
              AND c.id IN (10,10)
            """);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);

        Assert.Equal("'Anna'", Assert.Single(suggestions.Cases).Arguments.Single());
        await f.AssertCandidatesReturnRows(plan, suggestions);
    }

    [PostgreSqlMetadataFact]
    public async Task DetailedOrderExportSamplesTheLowerCoalesceNotePatternWithAllParameters()
    {
        await using var f = await Fixture.Create();
        await f.Execute($$"""
            CREATE TABLE {{f.Schema}}.export_orders(order_id integer, customer_id integer, order_date timestamp,
                order_status text, sales_channel text, notes text);
            INSERT INTO {{f.Schema}}.export_orders VALUES
                (1,10,'2025-01-03 12:00','Paid','Web',$note$Expedited_100%\$note$),
                (2,20,'2024-06-07 08:00','Cancelled','Store',NULL);
            """);
        var plan = await f.Report("p_date_from date, p_date_to date, p_status text DEFAULT NULL, p_channel text DEFAULT NULL, p_note_fragment text DEFAULT NULL, p_limit integer DEFAULT 1000", $"""
            SELECT o.order_id
            FROM {f.Schema}.export_orders o JOIN {f.Schema}.customers c ON c.id=o.customer_id
            WHERE date(o.order_date) BETWEEN p_date_from AND p_date_to
              AND (p_status IS NULL OR lower(o.order_status)=lower(p_status))
              AND (p_channel IS NULL OR lower(o.sales_channel)=lower(p_channel))
              AND (p_note_fragment IS NULL OR lower(coalesce(o.notes, '')) LIKE '%' || lower(p_note_fragment) || '%')
              AND o.order_id IN (1,1)
            ORDER BY o.order_date DESC LIMIT p_limit
            """);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", "", "", "", "", ""], f.Options, f.Password);

        var candidate = Assert.Single(suggestions.Cases);
        Assert.Equal(new[] { "'2025-01-03'", "'2025-01-03'", "'Paid'", "'Web'" }, candidate.Arguments.Take(4));
        Assert.Equal(@"expedited\_100\%\\", (string)(await f.Scalar("SELECT " + candidate.Arguments[4]))!);
        Assert.Equal("1000", candidate.Arguments[5]);
        Assert.Equal("", suggestions.Message);
        await f.AssertCandidatesReturnRows(plan, suggestions);
        Assert.Equal(plan.Source.Definition, await f.Definition());
        Assert.Equal(2L, (long)(await f.Scalar($"SELECT count(*) FROM {f.Schema}.export_orders"))!);
    }

    [PostgreSqlMetadataFact]
    public async Task LikeSamplesEscapeWildcardsQuotesAndTrailingBackslashes()
    {
        await using var f = await Fixture.Create();
        await f.InsertCustomer(40, @"O'Brien_100%\");
        await f.InsertCustomer(41, @"O'BrienX100zz\");
        var plan = await f.Report("p_note_fragment text", $"SELECT c.id FROM {f.Schema}.customers c WHERE c.name LIKE p_note_fragment AND c.id = 40 AND c.country IN ('HU','HU')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);

        var candidate = Assert.Single(suggestions.Cases);
        string literal = candidate.Arguments.Single();
        Assert.Equal(@"O'Brien\_100\%\\", (string)(await f.Scalar("SELECT " + literal))!);
        Assert.Equal(1L, (long)(await f.Scalar($"SELECT count(*) FROM {f.Schema}.customers WHERE id >= 40 AND name LIKE {literal}"))!);
        var report = await f.Service.TestAsync(plan, [new(candidate.Name, candidate.Arguments)], 5, f.Options, f.Password);
        var row = Assert.Single(report.Cases);
        Assert.Equal(ResultCheckStatus.MatchingRows, row.ResultCheck.Status);
        Assert.Equal(1L, row.ResultCheck.OriginalRows);
        Assert.Equal(1L, row.ResultCheck.SuggestedRows);
        Assert.Equal(plan.Source.Definition, await f.Definition());
        Assert.Equal(4L, await f.RowCount());
    }

    [PostgreSqlMetadataFact]
    public async Task TextPatternSamplingDoesNotExecuteTheOriginalTargetExpression()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_note_fragment text", $"SELECT 1/(c.id-c.id) FROM {f.Schema}.customers c WHERE pg_catalog.upper(coalesce(c.name, '')) LIKE '%' || pg_catalog.upper(p_note_fragment) || '%' AND c.id IN (10,10)");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);

        var candidate = Assert.Single(suggestions.Cases);
        Assert.Equal("'ANNA'", candidate.Arguments.Single());
        Assert.DoesNotContain("nullával osztás", suggestions.Message);
        var report = await f.Service.TestAsync(plan, [new(candidate.Name, candidate.Arguments)], 5, f.Options, f.Password);
        Assert.Equal(ResultCheckStatus.Inconclusive, Assert.Single(report.Cases).ResultCheck.Status);
        Assert.False(report.CanApply);
        Assert.Equal(plan.Source.Definition, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task ComplexTextPatternsStillRequireManualValues()
    {
        foreach (var (operation, pattern) in new[]
        {
            ("LIKE", "p_note_fragment || p_other"),
            ("LIKE", "'fixed-' || p_note_fragment || '%'"),
            ("LIKE", "'%' || lower(p_note_fragment) || '%'"),
            ("NOT LIKE", "p_note_fragment")
        })
        {
            await using var f = await Fixture.Create();
            var plan = await f.Report("p_note_fragment text, p_other text DEFAULT ''", $"SELECT c.id FROM {f.Schema}.customers c WHERE c.name {operation} {pattern} AND c.id IN (10,10)");

            var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", ""], f.Options, f.Password);

            Assert.Empty(suggestions.Cases);
            Assert.Contains("tábla–oszlop kapcsolat", suggestions.Message);
        }
    }

    [PostgreSqlMetadataFact]
    public async Task ExclusiveDateUpperBoundIncludesTheSampledTimestamp()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_from date, p_to date", $"SELECT o.id FROM {f.Schema}.orders o WHERE o.ordered_at>=p_from AND o.ordered_at<p_to AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", ""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate => Assert.NotEqual(candidate.Arguments[0], candidate.Arguments[1]));
        await f.AssertCandidatesReturnRows(plan, suggestions);
    }

    [PostgreSqlMetadataFact]
    public async Task MultipleParametersFromOneTableKeepTheSameSampledRow()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_customer integer, p_amount numeric", $"SELECT o.id FROM {f.Schema}.orders o WHERE o.customer_id=p_customer AND o.amount=p_amount AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", ""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate => Assert.Contains(string.Join(",", candidate.Arguments), new[] { "10,10", "20,20" }));
        await f.AssertCandidatesReturnRows(plan, suggestions);
    }

    [PostgreSqlMetadataFact]
    public async Task SamplesDoNotExecuteTheOriginalJoinAndMeasurementCanFindNoRows()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_customer integer, p_country text", $"SELECT o.id FROM {f.Schema}.orders o JOIN {f.Schema}.customers c ON false WHERE o.customer_id=p_customer AND c.country=p_country AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", ""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate =>
        {
            Assert.Contains(candidate.Arguments[0], new[] { "10", "20" });
            Assert.Contains(candidate.Arguments[1], new[] { "'HU'", "'DE'" });
        });
        var candidate = suggestions.Cases[0];
        var report = await f.Service.TestAsync(plan, [new(candidate.Name, candidate.Arguments)], 5, f.Options, f.Password);
        Assert.True(Assert.Single(report.Cases).ResultCheck.BothEmpty);
        Assert.False(report.CanApply);
    }

    [PostgreSqlMetadataFact]
    public async Task OriginalTargetExpressionIsOnlyEvaluatedDuringMeasurement()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_customer integer", $"SELECT (1/(o.amount-o.amount))::integer FROM {f.Schema}.orders o WHERE o.customer_id=p_customer AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.DoesNotContain("nullával osztás", suggestions.Message);
        var candidate = suggestions.Cases[0];
        var report = await f.Service.TestAsync(plan, [new(candidate.Name, candidate.Arguments)], 5, f.Options, f.Password);
        Assert.Equal(ResultCheckStatus.Inconclusive, Assert.Single(report.Cases).ResultCheck.Status);
        Assert.False(report.CanApply);
        Assert.Equal(4L, await f.RowCount());
    }

    [PostgreSqlMetadataFact]
    public async Task YearSampleIgnoresCteJoinsAndGroupedReportExecution()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"CREATE TABLE {f.Schema}.items(order_id integer, quantity integer); CREATE TABLE {f.Schema}.reviews(customer_id integer, rating numeric)");
        var plan = await f.Report("p_year integer, p_min_revenue numeric DEFAULT 0, p_min_rating numeric DEFAULT 0, p_limit integer DEFAULT 200", $"""
            WITH sales AS MATERIALIZED (
                SELECT o.customer_id, o.id, o.amount, i.quantity
                FROM {f.Schema}.orders o JOIN {f.Schema}.items i ON i.order_id=o.id
                WHERE extract(year FROM o.ordered_at)=p_year AND o.status NOT IN ('cancelled','returned')
            )
            SELECT DISTINCT c.id, coalesce(sum(s.amount),0)::numeric AS revenue,
                (SELECT avg(r.rating)::numeric FROM {f.Schema}.reviews r WHERE r.customer_id=c.id) AS average_rating,
                (SELECT count(*) FROM {f.Schema}.reviews rc WHERE rc.customer_id=c.id) AS review_count,
                1/(c.id-c.id) AS target_error
            FROM {f.Schema}.customers c LEFT JOIN sales s ON s.customer_id=c.id
            WHERE coalesce((SELECT avg(rf.rating)::numeric FROM {f.Schema}.reviews rf WHERE rf.customer_id=c.id),0)>=p_min_rating
            GROUP BY c.id HAVING coalesce(sum(s.amount),0)>=p_min_revenue
            ORDER BY 2 DESC, 1 LIMIT p_limit
            """);
        Assert.True(plan.CanTest, plan.TestBlockReason);

        var progress = new SampleProgress();
        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", "", "", ""], f.Options, f.Password, progress);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate =>
        {
            Assert.Contains(candidate.Arguments[0], new[] { "2023", "2024" });
            Assert.Equal(new[] { "0", "0", "200" }, candidate.Arguments.Skip(1));
        });
        Assert.Contains(progress.Messages, message => message.Contains(f.Schema + ".orders"));
        Assert.DoesNotContain(progress.Messages, message => message.Contains(f.Schema + ".items"));
        Assert.Equal(plan.Source.Definition, await f.Definition());
    }

    [PostgreSqlMetadataFact]
    public async Task AmbiguousColumnWithMultipleTablesNeedsAManualValue()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_id integer", $"SELECT o.id FROM {f.Schema}.orders o JOIN {f.Schema}.customers c ON c.id=o.customer_id WHERE id=p_id AND o.status IN ('paid','paid')");

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, [""], f.Options, f.Password);

        Assert.Empty(suggestions.Cases);
        Assert.Contains("tábla–oszlop kapcsolat", suggestions.Message);
    }

    [PostgreSqlMetadataFact]
    public async Task IdenticalColumnSamplesInDifferentScopesKeepBothParameterBindings()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_first integer, p_second integer", $"""
            SELECT o.id FROM {f.Schema}.orders o WHERE o.customer_id=p_first AND o.status IN ('paid','paid');
            RETURN QUERY SELECT o.id FROM {f.Schema}.orders o WHERE o.customer_id=p_second AND o.status IN ('paid','paid')
            """);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", ""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate => Assert.All(candidate.Arguments, value => Assert.Contains(value, new[] { "10", "20" })));
    }

    [PostgreSqlMetadataFact]
    public async Task ConflictingSampleDoesNotHideAnotherSourceForAMissingParameter()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"CREATE TABLE {f.Schema}.second(b numeric,c integer); INSERT INTO {f.Schema}.second VALUES (999,7); CREATE TABLE {f.Schema}.third(c integer); INSERT INTO {f.Schema}.third VALUES (8)");
        var plan = await f.Report("p_a integer, p_b numeric, p_c integer", $"""
            SELECT o.id FROM {f.Schema}.orders o WHERE o.customer_id=p_a AND o.amount=p_b AND o.status IN ('paid','paid');
            RETURN QUERY SELECT s.c FROM {f.Schema}.second s WHERE s.b=p_b AND s.c=p_c AND s.c IN (7,7);
            RETURN QUERY SELECT t.c FROM {f.Schema}.third t WHERE t.c=p_c AND t.c IN (8,8)
            """);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["", "", ""], f.Options, f.Password);

        Assert.NotEmpty(suggestions.Cases);
        Assert.All(suggestions.Cases, candidate =>
        {
            Assert.Contains(string.Join(",", candidate.Arguments.Take(2)), new[] { "10,10", "20,20" });
            Assert.Equal("8", candidate.Arguments[2]);
        });
    }

    [PostgreSqlMetadataFact]
    public async Task UnsafeFunctionIsNotExecutedEvenWhenAColumnCouldSupplyTheParameter()
    {
        await using var f = await Fixture.Create();
        await f.Execute($"CREATE SEQUENCE {f.Schema}.effects");
        var plan = await f.Report("p_customer integer", $"SELECT o.id FROM {f.Schema}.orders o WHERE o.customer_id=p_customer AND nextval('{f.Schema}.effects')>0 AND o.status IN ('paid','paid')");
        Assert.False(plan.CanTest);

        var suggestions = await f.Service.SuggestTestCasesAsync(plan, ["999999"], f.Options, f.Password);

        Assert.Empty(suggestions.Cases);
        Assert.False((bool)(await f.Scalar($"SELECT is_called FROM {f.Schema}.effects"))!);
        Assert.Equal(4L, await f.RowCount());
    }

    [PostgreSqlMetadataFact]
    public async Task ChangedRoutineDefinitionBlocksSuggestionsFromTheStalePlan()
    {
        await using var f = await Fixture.Create();
        var plan = await f.Report("p_customer integer", $"SELECT o.id FROM {f.Schema}.orders o WHERE o.customer_id=p_customer AND o.status IN ('paid','paid')");
        await f.Execute(plan.Source.Definition.Replace("-- Keep the source unchanged.", "-- Source changed after preparation.", StringComparison.Ordinal));
        string edited = await f.Definition();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => f.Service.SuggestTestCasesAsync(plan, ["999999"], f.Options, f.Password));

        Assert.Contains("megváltozott", ex.Message);
        Assert.Equal(edited, await f.Definition());
    }

    [Fact]
    public async Task CancelledSearchDoesNotTryToOpenADatabaseConnection()
    {
        var service = new RoutineOptimizationService();
        var plan = service.Prepare(new(new(42, "lab", "report", "f", "p_customer integer"), """
            CREATE FUNCTION lab.report(p_customer integer) RETURNS SETOF integer LANGUAGE sql AS $$
            SELECT o.id FROM lab.orders o WHERE o.customer_id=p_customer AND o.status IN ('paid','paid')
            $$;
            """));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SuggestTestCasesAsync(plan, ["999999"],
            new() { Host = "does-not-exist.invalid", Database = "unused", Username = "unused", Schema = "lab" }, "", token: cancellation.Token));
    }

    private sealed class SampleProgress : IProgress<string>
    {
        public List<string> Messages { get; } = [];
        public void Report(string value) => Messages.Add(value);
    }

    private sealed class Fixture(NpgsqlConnection connection, DatabaseConnectionOptions options, string password, string schema) : IAsyncDisposable
    {
        public string Schema => schema;
        public DatabaseConnectionOptions Options => options;
        public string Password => password;
        public RoutineOptimizationService Service { get; } = new();

        public async Task<RoutineOptimizationPlan> Report(string parameters, string query)
        {
            await Execute($$"""
                CREATE FUNCTION {{schema}}.report({{parameters}}) RETURNS SETOF integer LANGUAGE plpgsql STABLE AS $body$
                BEGIN
                    -- Keep the source unchanged.
                    RAISE EXCEPTION 'The routine must never be invoked';
                    RETURN QUERY {{query}};
                END;
                $body$;
                """);
            var routine = Assert.Single((await new PostgreSqlRoutineCatalogService().SearchAsync(options, password, "report", schema)).Where(r => r.Name == "report"));
            var plan = Service.Prepare(new RoutineSource(routine, await Definition()));
            Assert.True(plan.HasChanges, string.Join(" ", plan.Notices));
            return plan;
        }
        public async Task AssertCandidatesReturnRows(RoutineOptimizationPlan plan, RoutineTestValueSuggestions suggestions)
        {
            foreach (var candidate in suggestions.Cases)
            {
                var report = await Service.TestAsync(plan, [new(candidate.Name, candidate.Arguments)], 5, options, password);
                Assert.NotEmpty(report.Cases);
                Assert.All(report.Cases, row =>
                {
                    Assert.Equal(ResultCheckStatus.MatchingRows, row.ResultCheck.Status);
                    Assert.True(row.ResultCheck.OriginalRows > 0, row.Message);
                    Assert.NotNull(row.Execution);
                });
            }
        }
        public Task Execute(string sql) => connection.ExecuteTestSqlAsync(sql);
        public async Task<object?> Scalar(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            return await command.ExecuteScalarAsync();
        }
        public async Task<string> Definition()
        {
            await using var command = new NpgsqlCommand("SELECT pg_catalog.pg_get_functiondef(p.oid) FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname=$1 AND p.proname='report'", connection);
            command.Parameters.AddWithValue(schema);
            return (string)(await command.ExecuteScalarAsync())!;
        }
        public async Task<long> RowCount() => (long)(await Scalar($"SELECT count(*) FROM {schema}.orders"))!;
        public async Task InsertCustomer(int id, string name)
        {
            await using var command = new NpgsqlCommand($"INSERT INTO {schema}.customers VALUES ($1,$2,'HU')", connection);
            command.Parameters.AddWithValue(id); command.Parameters.AddWithValue(name);
            await command.ExecuteNonQueryAsync();
        }
        public static async Task<Fixture> Create()
        {
            var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("SQLPLAN_METADATA_TEST_CONNECTION")!) { Pooling = false };
            var connection = new NpgsqlConnection(builder.ConnectionString);
            await connection.OpenAsync();
            string schema = "routine_values_" + Guid.NewGuid().ToString("N");
            var options = new DatabaseConnectionOptions
            {
                Host = builder.Host!,
                Port = builder.Port,
                Database = builder.Database!,
                Username = builder.Username!,
                Schema = schema,
                TlsMode = DatabaseTlsMode.Disable
            };
            var fixture = new Fixture(connection, options, builder.Password ?? "", schema);
            try
            {
                await fixture.Execute($$"""
                    CREATE SCHEMA {{schema}};
                    CREATE TABLE {{schema}}.customers(id integer PRIMARY KEY, name text, country text);
                    CREATE TABLE {{schema}}.orders(id integer PRIMARY KEY, customer_id integer, ordered_at timestamp, amount numeric, status text);
                    INSERT INTO {{schema}}.customers VALUES (10,'Anna','HU'), (20,'Bela','DE'), (30,'Empty','HU');
                    INSERT INTO {{schema}}.orders VALUES
                        (1,10,'2024-02-29 12:30',10,'paid'),
                        (2,20,'2023-08-03 14:15',20,'paid'),
                        (3,10,'2024-01-15 01:02',30,'cancelled'),
                        (4,30,'2022-01-01 04:05',40,'cancelled');
                    """);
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
