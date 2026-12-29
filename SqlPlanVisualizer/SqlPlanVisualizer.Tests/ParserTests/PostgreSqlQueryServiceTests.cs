using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Analysis.Rules;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;

namespace SqlPlanVisualizer.Tests.ParserTests
{
    public class PostgreSqlQueryServiceTests
    {
        private static SqlStatementSummary ParseSingle(string sql)
        {
            var summary = new PostgreSqlQueryService().ParseSummary(sql);

            Assert.True(summary.IsSuccess, summary.ErrorMessage);

            return Assert.Single(summary.Statements);
        }

        private static SqlAnalysisFinding AssertFinding(ISqlAnalysisRule rule, SqlStatementSummary statement, string id, int? offset)
        {
            var finding = Assert.Single(rule.Analyze(statement));
            Assert.Equal(id, finding.RuleId);
            Assert.Equal(statement.StatementIndex, finding.StatementIndex);
            Assert.Equal(offset, finding.SourceOffset);
            return finding;
        }

        [Fact]
        public void ParseSummary_Wildcard_SkipsDirectExistsProjection()
        {
            string sql = "SELECT c.* FROM customers c WHERE EXISTS (SELECT * FROM orders);";

            var statement = ParseSingle(sql);
            var occurrence = Assert.Single(statement.WildcardProjections);

            Assert.Equal("SELECT", statement.StatementType);
            Assert.Equal("c", occurrence.Qualifier);
            Assert.Equal((int?)sql.IndexOf("c.*", StringComparison.Ordinal), occurrence.SourceOffset);
            var finding = AssertFinding(new SelectStarRule(), statement, "SELECT_STAR", occurrence.SourceOffset);
            Assert.Contains("c.*", finding.Description);
        }

        [Fact]
        public void ParseSummary_Distinct_ReturnsOccurrence()
        {
            var statement = ParseSingle("SELECT DISTINCT c.customer_id FROM customers c JOIN orders o ON o.customer_id = c.customer_id;");

            var occurrence = Assert.Single(statement.DistinctOccurrences);

            Assert.False(occurrence.IsDistinctOn);
            Assert.True(occurrence.HasJoin);
        }

        [Fact]
        public void ParseSummary_NullComparison_SkipsIsNull()
        {
            var statement = ParseSingle("SELECT order_id FROM orders WHERE status = NULL OR customer_id IS NULL;");

            var occurrence = Assert.Single(statement.NullComparisons);

            Assert.Equal("=", occurrence.Operator);
        }

        [Fact]
        public void ParseSummary_Limit_ReturnsValueAndOrdering()
        {
            var statement = ParseSingle("SELECT order_id FROM orders ORDER BY order_id LIMIT 20;");

            var occurrence = Assert.Single(statement.LimitOccurrences);

            Assert.Equal(20L, occurrence.RowLimit);
            Assert.True(occurrence.HasOrderBy);
        }

        [Fact]
        public void ParseSummary_Like_HandlesEscapeAndOnlyReportsMatchingPatterns()
        {
            var statement = ParseSingle("SELECT email FROM customers WHERE email ILIKE 'adam!_%' ESCAPE '!' OR email ILIKE '%adam' OR email LIKE 'adam' OR email LIKE 'eva%'");
            Assert.Equal(4, statement.LikeOccurrences.Count);
            var escaped = Assert.Single(statement.LikeOccurrences, o => o.Pattern == "adam!_%");
            Assert.True(escaped.IsCaseInsensitive);
            Assert.True(escaped.HasWildcard);
            Assert.False(escaped.HasLeadingWildcard);
            var leading = Assert.Single(statement.LikeOccurrences, o => o.Pattern == "%adam");
            var literal = Assert.Single(statement.LikeOccurrences, o => o.Pattern == "adam");
            var finding = AssertFinding(new LeadingWildcardSearchRule(), statement, "LEADING_WILDCARD_SEARCH", leading.SourceOffset);
            Assert.Contains("%adam", finding.Description);
            Assert.Contains("ILIKE", finding.Description);
            finding = AssertFinding(new LikeWithoutWildcardRule(), statement, "LIKE_WITHOUT_WILDCARD", literal.SourceOffset);
            Assert.Contains("adam", finding.Description);
        }

        [Fact]
        public void ParseSummary_FunctionOnColumn_SkipsSelectList()
        {
            var statement = ParseSingle("SELECT upper(c.email) FROM customers c WHERE lower(c.email) = 'adam';");

            var occurrence = Assert.Single(statement.FunctionOnColumnOccurrences);

            Assert.Equal("lower", occurrence.FunctionName);
            Assert.Equal("email", occurrence.ColumnName);
            Assert.Equal("c", occurrence.Qualifier);
            var finding = AssertFinding(new FunctionOnColumnRule(), statement, "FUNCTION_ON_COLUMN", occurrence.SourceOffset);
            Assert.Contains("lower(c.email)", finding.Description);
        }

        [Fact]
        public void ParseSummary_Casts_RouteToSeparateRules()
        {
            var statement = ParseSingle("SELECT order_id FROM orders c WHERE created_at::date = DATE '2026-10-25' AND order_id::text = '123' AND c.customer_id::bigint = 456;");

            Assert.Equal(3, statement.CastOnColumnOccurrences.Count);

            var dateFinding = Assert.Single(new DateCastInPredicateRule().Analyze(statement));
            var textFinding = Assert.Single(new TextCastInPredicateRule().Analyze(statement));
            var generalFinding = Assert.Single(new CastOnColumnRule().Analyze(statement));

            Assert.Equal("DATE_CAST_IN_PREDICATE", dateFinding.RuleId);
            Assert.Equal("TEXT_CAST_IN_PREDICATE", textFinding.RuleId);
            Assert.Equal("CAST_ON_COLUMN", generalFinding.RuleId);
            Assert.Equal(statement.StatementIndex, generalFinding.StatementIndex);
            Assert.Equal(statement.CastOnColumnOccurrences.Single(o => o.ColumnName == "customer_id").SourceOffset, generalFinding.SourceOffset);
            Assert.Contains("c.customer_id", generalFinding.Description);
            Assert.Contains("pg_catalog.int8", generalFinding.Description);
        }

        [Fact]
        public void ParseSummary_Arithmetic_PreservesOperandOrder()
        {
            var statement = ParseSingle("SELECT order_id FROM orders o WHERE 100 / total_amount > 2 AND o.total_amount / 2 > 10;");
            Assert.Equal(2, statement.ArithmeticOnColumnOccurrences.Count);
            var right = Assert.Single(statement.ArithmeticOnColumnOccurrences, o => !o.IsColumnOnLeft);
            var left = Assert.Single(statement.ArithmeticOnColumnOccurrences, o => o.IsColumnOnLeft);
            Assert.Equal("total_amount", right.ColumnName);
            Assert.Equal("/", right.Operator);
            Assert.Equal(100L, right.ConstantValue);
            var findings = new ArithmeticOnColumnRule().Analyze(statement);
            Assert.Equal(2, findings.Count);
            Assert.All(findings, f =>
            {
                Assert.Equal("ARITHMETIC_ON_COLUMN", f.RuleId);
                Assert.Equal(statement.StatementIndex, f.StatementIndex);
            });
            Assert.Contains("100 / total_amount", Assert.Single(findings, f => f.SourceOffset == right.SourceOffset).Description);
            Assert.Contains("o.total_amount / 2", Assert.Single(findings, f => f.SourceOffset == left.SourceOffset).Description);
        }

        [Fact]
        public void ParseSummary_NotInSubquery_ReturnsOccurrence()
        {
            var statement = ParseSingle("SELECT c.customer_id FROM customers c WHERE c.customer_id NOT IN (SELECT customer_id FROM orders);");

            var occurrence = Assert.Single(statement.NotInSubqueryOccurrences);

            Assert.Equal("customer_id", occurrence.ColumnName);
            Assert.Equal("c", occurrence.Qualifier);
            var finding = AssertFinding(new NotInSubqueryRule(), statement, "NOT_IN_SUBQUERY", occurrence.SourceOffset);
            Assert.Contains("c.customer_id", finding.Description);
        }

        [Fact]
        public void ParseSummary_YearExtraction_SkipsOtherDateParts()
        {
            var statement = ParseSingle("SELECT order_id FROM orders WHERE EXTRACT(YEAR FROM created_at) = 2026 AND EXTRACT(MONTH FROM created_at) = 10;");

            var occurrence = Assert.Single(statement.YearExtractionOccurrences);

            Assert.Equal("extract", occurrence.FunctionName);
            Assert.Equal("created_at", occurrence.ColumnName);
            Assert.Equal("=", occurrence.ComparisonOperator);
            var finding = AssertFinding(new YearExtractionInPredicateRule(), statement, "YEAR_EXTRACTION_IN_PREDICATE", occurrence.SourceOffset);
            Assert.Contains("EXTRACT(YEAR FROM created_at)", finding.Description);
        }

        [Fact]
        public void ParseSummary_Concatenation_ReturnsOneOccurrenceForChain()
        {
            var statement = ParseSingle("SELECT customer_id FROM customers c WHERE c.first_name || ' ' || c.last_name = 'Adam Kovacs';");

            var occurrence = Assert.Single(statement.ConcatenationOccurrences);

            Assert.Equal(new[] { "c.first_name", "c.last_name" }, occurrence.ColumnReferences);
            var finding = AssertFinding(new ConcatenationInPredicateRule(), statement, "CONCATENATION_IN_PREDICATE", occurrence.SourceOffset);
            Assert.Contains("c.first_name", finding.Description);
            Assert.Contains("c.last_name", finding.Description);
        }

        [Fact]
        public void ParseSummary_OptionalParameter_RequiresMatchingParameters()
        {
            var statement = ParseSingle("SELECT customer_id FROM customers c WHERE ($1 = c.customer_id OR $1 IS NULL) AND ($2 IS NULL OR c.customer_id = $3);");

            var occurrence = Assert.Single(statement.OptionalParameterFilters);

            Assert.Equal(1, occurrence.ParameterNumber);
            Assert.Equal("customer_id", occurrence.ColumnName);
            var finding = AssertFinding(new OptionalParameterFilterRule(), statement, "OPTIONAL_PARAMETER_FILTER", occurrence.SourceOffset);
            Assert.Contains("$1 IS NULL OR c.customer_id = $1", finding.Description);
        }

        [Fact]
        public void ParseSummary_Case_ReturnsSelectedColumns()
        {
            var statement = ParseSingle("SELECT customer_id FROM customers c WHERE CASE WHEN $1 = 'email' THEN c.email ELSE c.phone END = $2;");

            var occurrence = Assert.Single(statement.CaseInPredicateOccurrences);

            Assert.Equal(1, occurrence.SelectorParameterNumber);
            Assert.Equal(2, occurrence.ComparisonParameterNumber);
            Assert.Equal("c.email", occurrence.ThenColumn);
            Assert.Equal("c.phone", occurrence.ElseColumn);
            var finding = AssertFinding(new CaseInPredicateRule(), statement, "CASE_IN_PREDICATE", occurrence.SourceOffset);
            Assert.Contains("c.email", finding.Description);
            Assert.Contains("c.phone", finding.Description);
            Assert.Contains("$1", finding.Description);
            Assert.Contains("$2", finding.Description);
        }

        [Fact]
        public void ParseSummary_NotInWithNull_ReturnsOneOccurrence()
        {
            string sql = "SELECT customer_id FROM customers WHERE customer_id NOT IN (NULL, 1, NULL);";

            var statement = ParseSingle(sql);
            var occurrence = Assert.Single(statement.NotInWithNullLiterals);

            Assert.Equal((int?)sql.IndexOf("NULL", StringComparison.Ordinal), occurrence.SourceOffset);
            var finding = AssertFinding(new NotInWithNullLiteralRule(), statement, "NOT_IN_WITH_NULL_LITERAL", occurrence.SourceOffset);
            Assert.DoesNotContain("select_stmt", finding.Description);
        }

        [Fact]
        public void ParseSummary_CountForExistence_SkipsCountColumn()
        {
            var statement = ParseSingle("SELECT customer_id FROM customers WHERE (SELECT COUNT(*) FROM orders) > 0 AND (SELECT COUNT(order_id) FROM orders) > 0;");

            var occurrence = Assert.Single(statement.CountForExistenceOccurrences);
            var finding = AssertFinding(new CountForExistenceRule(), statement, "COUNT_FOR_EXISTENCE", occurrence.SourceOffset);
            Assert.DoesNotContain("select_stmt", finding.Description);
        }

        [Theory]
        [InlineData("o.id", "o.id", true)]
        [InlineData("o.id", "c.id", false)]
        [InlineData("o.id", "id", false)]
        [InlineData("o.\"Év\"", "o.\"Év\"", true)]
        [InlineData("o.\"Év\"", "o.\"év\"", false)]
        public void HavingGroupKeyComparisonPreservesQualifiersAndQuotedNames(string groupKey, string filterKey, bool matches)
        {
            var statement = ParseSingle($"SELECT {groupKey}, COUNT(*) FROM orders o, customers c GROUP BY {groupKey} HAVING {filterKey} > 1");
            Assert.Equal(matches ? 1 : 0, statement.RowFiltersInHaving.Count);
        }

        [Fact]
        public void ParseSummary_Having_CollectsOnlyGroupKeyFilter()
        {
            var statement = ParseSingle("SELECT o.customer_id, COUNT(*) FROM orders o GROUP BY o.customer_id HAVING 100 > o.customer_id AND COUNT(*) > 5;");
            var occurrence = Assert.Single(statement.RowFiltersInHaving);
            Assert.Equal("customer_id", occurrence.ColumnName);
            Assert.Equal(">", occurrence.Operator);
            Assert.Equal(100L, occurrence.ConstantValue);
            Assert.False(occurrence.IsColumnOnLeft);
            var finding = AssertFinding(new RowFilterInHavingRule(), statement, "ROW_FILTER_IN_HAVING", occurrence.SourceOffset);
            Assert.Contains("100 > o.customer_id", finding.Description);
        }

        [Fact]
        public void ParseSummary_CartesianProduct_ReturnsRelations()
        {
            var statement = ParseSingle("SELECT c.customer_id, o.order_id FROM public.customers c, orders o;");

            var occurrence = Assert.Single(statement.PossibleCartesianProducts);

            Assert.Equal(new[] { "public.customers AS c", "orders AS o" }, occurrence.Relations);
            var finding = AssertFinding(new PossibleCartesianProductRule(), statement, "POSSIBLE_CARTESIAN_PRODUCT", occurrence.SourceOffset);
            Assert.Contains("public.customers AS c", finding.Description);
            Assert.Contains("orders AS o", finding.Description);
        }

        [Fact]
        public void ParseSummary_Offset_ReturnsValueAndPositionAndHonorsThreshold()
        {
            const string sql = "SELECT order_id FROM orders ORDER BY order_id LIMIT 20 OFFSET 500;";
            var statement = ParseSingle(sql);
            var occurrence = Assert.Single(statement.OffsetOccurrences);
            Assert.Equal(500L, occurrence.RowOffset);
            Assert.Equal((int?)sql.IndexOf("500", StringComparison.Ordinal), occurrence.SourceOffset);
            var rule = new LargeOffsetRule(threshold: 500);
            AssertFinding(rule, statement, "LARGE_OFFSET", occurrence.SourceOffset);
            occurrence.RowOffset = 499;
            Assert.Empty(rule.Analyze(statement));
        }

        [Fact]
        public void ParseSummary_Union_SkipsUnionAllNode()
        {
            var statement = ParseSingle("SELECT email FROM customers UNION SELECT email FROM archived_customers UNION ALL SELECT email FROM old_customers;");

            var occurrence = Assert.Single(statement.UnionDeduplications);
            var finding = AssertFinding(new UnionDeduplicationRule(), statement, "UNION_DEDUPLICATION", occurrence.SourceOffset);
            Assert.False(string.IsNullOrWhiteSpace(finding.Recommendation));
        }

        [Fact]
        public void ParseSummary_NaturalJoin_SkipsExplicitJoin()
        {
            var statement = ParseSingle("SELECT c.customer_id FROM customers c NATURAL JOIN orders o JOIN contacts x ON x.customer_id = c.customer_id;");

            var occurrence = Assert.Single(statement.NaturalJoins);
            var finding = AssertFinding(new NaturalJoinUsageRule(), statement, "NATURAL_JOIN_USAGE", occurrence.SourceOffset);
            Assert.False(string.IsNullOrWhiteSpace(finding.Recommendation));
        }

        [Fact]
        public void ParseSummary_RandomOrdering_SkipsSelectListCall()
        {
            string sql = "SELECT order_id, random() FROM orders ORDER BY random();";

            var statement = ParseSingle(sql);
            var occurrence = Assert.Single(statement.RandomOrderings);

            Assert.Equal((int?)sql.LastIndexOf("random()", StringComparison.Ordinal), occurrence.SourceOffset);
            var finding = AssertFinding(new RandomOrderingRule(), statement, "RANDOM_ORDERING", occurrence.SourceOffset);
            Assert.False(string.IsNullOrWhiteSpace(finding.Recommendation));
        }

        [Fact]
        public void ParseSummary_MultipleStatements_KeepsDataSeparate()
        {
            string sql = "SELECT c.* FROM customers c; SELECT o.* FROM customers o WHERE email LIKE '%adam%';";

            var summary = new PostgreSqlQueryService().ParseSummary(sql);

            Assert.True(summary.IsSuccess, summary.ErrorMessage);
            Assert.Equal(2, summary.Statements.Count);

            Assert.Equal(1, summary.Statements[0].StatementIndex);
            Assert.Empty(summary.Statements[0].LikeOccurrences);

            Assert.Equal(2, summary.Statements[1].StatementIndex);
            var occurrence = Assert.Single(summary.Statements[1].LikeOccurrences);

            Assert.Equal("%adam%", occurrence.Pattern);
            Assert.Equal((int?)sql.IndexOf("LIKE", StringComparison.Ordinal), occurrence.SourceOffset);
            var findings = new SqlAnalysisService([new SelectStarRule()]).Analyze(summary.Statements);
            Assert.Equal(new[] { 1, 2 }, findings.Select(f => f.StatementIndex));
            Assert.All(findings, f => Assert.Equal("SELECT_STAR", f.RuleId));
            Assert.Equal((int?)sql.IndexOf("c.*", StringComparison.Ordinal), findings[0].SourceOffset);
            Assert.Equal((int?)sql.IndexOf("o.*", StringComparison.Ordinal), findings[1].SourceOffset);
            Assert.Contains("o.*", findings[1].Description);
        }

        [Fact]
        public void ParseSummary_OrderedLimit_DistinguishesTopLevelFromSubquery()
        {
            const string sql = """
        SELECT order_id
        FROM orders
        ORDER BY total_amount DESC
        LIMIT 100;

        SELECT order_id
        FROM (
            SELECT order_id
            FROM orders
            ORDER BY total_amount DESC
            LIMIT 100
        ) AS recent_orders;
        """;

            var result = new PostgreSqlQueryService().ParseSummary(sql);

            Assert.True(result.IsSuccess);
            Assert.Equal(2, result.Statements.Count);

            var outerQuery = Assert.IsType<SqlQueryBlockSummary>(
                result.Statements[0].TopLevelQuery);

            Assert.False(outerQuery.IsSetOperation);
            Assert.True(outerQuery.HasOrderBy);
            Assert.True(outerQuery.HasRowLimit);

            var queryWithSubquery = Assert.IsType<SqlQueryBlockSummary>(
                result.Statements[1].TopLevelQuery);

            Assert.False(queryWithSubquery.IsSetOperation);
            Assert.False(queryWithSubquery.HasOrderBy);
            Assert.False(queryWithSubquery.HasRowLimit);
        }

        [Fact]
        public void ParseSummary_WithAliasedTable_CollectsTopLevelRelation()
        {
            const string sql = """
        SELECT c.customer_id
        FROM public.customers AS c
        WHERE lower(c.email) = 'adam@example.com';
        """;

            var summary = new PostgreSqlQueryService().ParseSummary(sql);

            Assert.True(summary.IsSuccess);

            var statement = Assert.Single(summary.Statements);
            var query = Assert.IsType<SqlQueryBlockSummary>(statement.TopLevelQuery);
            var relation = Assert.Single(query.Relations);

            Assert.True(query.HasOnlyDirectRelations);
            Assert.Equal("customers", relation.RelationName);
            Assert.Equal("public", relation.SchemaName);
            Assert.Equal("c", relation.Alias);
        }
    }
}
