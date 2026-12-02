using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using Xunit;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Desktop.Services;

namespace SqlPlanVisualizer.Desktop.Tests
{
    public class AnalysisSummaryRewriteTests
    {
        [Fact]
        public async Task EmptyPlanSectionAndGeneralReviewRemainInactive()
        {
            var result = CreateResult(new SqlStatementSummary { StatementIndex = 1 });
            result.GeneralReviewRequested = true;
            var vm = new AnalysisSummaryViewModel(result);
            Assert.False(vm.HasPlanOverview);
            Assert.False(vm.HasSqlOverview);
            Assert.False(FeatureAvailability.GeneralDatabaseReview);
            Assert.False(vm.DatabaseReview.CanStart);
            var status = vm.DatabaseReview.Status;
            await vm.DatabaseReview.LoadAsync();
            Assert.Equal(status, vm.DatabaseReview.Status);
            Assert.Null(vm.DatabaseReview.Report);
        }

        [Theory]
        [InlineData("SELECT DISTINCT name FROM customers ORDER BY name LIMIT 10")]
        [InlineData("WITH q AS (SELECT name FROM customers) SELECT DISTINCT name FROM q")]
        [InlineData("SELECT DISTINCT c.name,o.id FROM customers c JOIN orders o ON c.id=o.customer_id")]
        public void Summary_ShowsBroaderAlternativeWithoutDatabaseMetadata(string sql)
        {
            var statement = new PostgreSqlQueryService().ParseSummary(sql).Statements[0];
            var vm = new AnalysisSummaryViewModel(CreateResult(statement), sql);
            var suggestion = Assert.Single(vm.RewriteSuggestions.Where(s => s.IsAlternative));
            Assert.False(suggestion.RequiresRelationalMetadata);
            Assert.Contains("AS MATERIALIZED", suggestion.SuggestedSql);
        }

        [Fact]
        public void Summary_ShowsRowNumberAlternativeWithoutUsingItAsExperimentalBaseline()
        {
            const string sql = "SELECT DISTINCT c.name FROM lab.customers c";
            var statement = new PostgreSqlQueryService().ParseSummary(sql).Statements[0];
            var result = CreateResult(statement);
            var table = new SqlPlanVisualizer.Core.Models.Database.DatabaseTableMetadata
            {
                Schema = "lab",
                Table = "customers",
                RelationKind = "r",
                HasDescendants = false,
                RowSecurity = false,
                Columns = [new() { Name = "name", TypeName = "text", TypeSchema = "pg_catalog", IsNullable = true }]
            };
            result.SetDatabaseMetadata(new(DateTimeOffset.UtcNow, "test",
                [new(table, Array.Empty<SqlPlanVisualizer.Core.Models.Database.IndexObservation>())], []));
            var vm = new AnalysisSummaryViewModel(result, sql);
            var alternative = Assert.Single(vm.RewriteSuggestions);
            Assert.True(alternative.IsAlternative);
            Assert.Contains("Mérhető alternatíva", alternative.DisplayName);
            vm.Experimental!.Options.Single(o => o.Key == "distinct").IsSelected = true;
            vm.Experimental.Create();
            var experimental = vm.RewriteSuggestions.Single(s => s.IsExperimental);
            Assert.Null(experimental.ExperimentalBase);
            Assert.DoesNotContain("row_number", experimental.SuggestedSql);
            Assert.Same(alternative, vm.RewriteSuggestions[0]);
        }

        [Fact]
        public void ExperimentalPanelHasNoUnrelatedOptionsAndKeepsManualAdvice()
        {
            var finding = new SqlAnalysisFinding { RuleId = "LIMIT_WITHOUT_ORDER", Title = "Sorrend", Recommendation = "Válassz rendezést." };
            var vm = new ExperimentalRewriteViewModel("SELECT id FROM customers LIMIT 10", null, _ => throw new Exception("Must not publish"), [finding]);
            Assert.Empty(vm.Options);
            Assert.False(vm.HasOptions);
            Assert.Same(finding, Assert.Single(vm.AdviceOnly));
            vm.Create();
            Assert.Contains("Válassz", vm.Status);
        }

        [Fact]
        public void ExperimentalPreviewPreservesAutomaticSuggestionAndDoesNotRequireDatabase()
        {
            const string sql = "SELECT DISTINCT * FROM customers c WHERE c.id + 10 > 20";
            var statement = new PostgreSqlQueryService().ParseSummary(sql).Statements[0];
            var vm = new AnalysisSummaryViewModel(CreateResult(statement), sql);
            var automatic = Assert.Single(vm.RewriteSuggestions);
            Assert.NotNull(vm.Experimental);
            vm.Experimental!.Options.Single(o => o.Key == "distinct").IsSelected = true;
            vm.Experimental.Create();
            Assert.Equal(2, vm.RewriteSuggestions.Count);
            Assert.Same(automatic, vm.RewriteSuggestions[0]);
            Assert.True(vm.RewriteSuggestions[1].IsExperimental);
            Assert.DoesNotContain("DISTINCT", vm.RewriteSuggestions[1].SuggestedSql);
            Assert.Null(vm.RewriteComparison);
        }

        [Fact]
        public void Summary_UsesSelectedStatementSnapshotWithoutChangingOriginalResult()
        {
            const string document = "SELECT 1; SELECT order_id FROM orders WHERE customer_id + 1 = 101;";
            var statement = new PostgreSqlQueryService().ParseSummary(document).Statements[1];
            var result = CreateResult(statement);
            var viewModel = new AnalysisSummaryViewModel(result, document);

            var suggestion = Assert.Single(viewModel.RewriteSuggestions);
            Assert.Contains("customer_id = 100", suggestion.SuggestedSql);
            Assert.DoesNotContain("SELECT 1", suggestion.OriginalSql);
            Assert.Same(result, viewModel.Result);
            Assert.Contains("(1)", viewModel.RewriteHeader);
        }

        [Fact]
        public void Summary_WithoutSourceOrWithInvalidSource_RemainsAvailable()
        {
            var result = CreateResult(new SqlStatementSummary { StatementIndex = 1, TextStart = 0, TextLength = 3 });
            Assert.Empty(new AnalysisSummaryViewModel(result).RewriteSuggestions);
            var invalid = new AnalysisSummaryViewModel(result, "???");
            Assert.Empty(invalid.RewriteSuggestions);
            Assert.Contains("nem dolgozható fel", invalid.RewriteStatus);
            Assert.Same(result, invalid.Result);
        }

        [Fact]
        public void Summary_RegistersNewRewritesAndSqlAnalysisRules()
        {
            const string sql = "SELECT x FROM t WHERE x IN (1)";
            var statement = new PostgreSqlQueryService().ParseSummary(sql).Statements[0];
            var viewModel = new AnalysisSummaryViewModel(CreateResult(statement), sql);
            Assert.Equal("SINGLETON_IN_REWRITE", Assert.Single(viewModel.RewriteSuggestions).RuleId);
            var settings = new AppSettings
            {
                SqlAnalysis = new SqlAnalysisSettings { LargeOffsetThreshold = 10000 },
                PlanAnalysis = new PlanAnalysisSettings
                {
                    RowEstimateMismatch = new() { RatioThreshold = 10, DifferenceThreshold = 1000 },
                    HighFilterRemoval = new() { MinimumRemovedRows = 1000, RemovalRatioThreshold = 0.9 },
                    HighHeapFetches = new() { MinimumHeapFetches = 1000 },
                    RepeatedSequentialScan = new() { MinimumLoops = 10, MinimumExaminedRows = 1000 },
                    LargeSortForLimit = new() { MinimumInputRows = 1000, InputOutputRatioThreshold = 10 }
                }
            };
            var service = AnalysisServiceFactory.CreateSqlAnalysisService(settings);
            Assert.Contains(service.Analyze(new[] { statement }), f => f.RuleId == "SINGLETON_IN");
            var expanded = new PostgreSqlQueryService().ParseSummary("SELECT (SELECT count(*) FROM lab.events e WHERE e.customer_id=c.id) FROM lab.customers c WHERE date_trunc('month',c.created_at)=DATE '2024-01-01'");
            var findings = service.Analyze(expanded.Statements);
            Assert.Contains(findings, f => f.RuleId == "DATE_TRUNC_IN_PREDICATE");
            Assert.Contains(findings, f => f.RuleId == "CORRELATED_SCALAR_SUBQUERY");
            var join = new PlanNode { NodeType = "Nested Loop", ActualLoops = 1 };
            join.AdditionalProperties["Rows Removed by Join Filter"] = System.Text.Json.JsonSerializer.SerializeToElement(10000);
            Assert.Contains(AnalysisServiceFactory.CreatePlanAnalysisService(settings).Analyze([join]), f => f.RuleId == "HIGH_JOIN_FILTER_REMOVAL");
        }

        [Fact]
        public void Summary_GeneratesRelationalRewriteFromAutomaticMetadata()
        {
            const string sql = "SELECT c.id FROM lab.customers c WHERE c.id NOT IN (SELECT o.id FROM lab.orders o)";
            var statement = new PostgreSqlQueryService().ParseSummary(sql).Statements[0];
            var result = CreateResult(statement);
            Assert.Empty(new AnalysisSummaryViewModel(result, sql).RewriteSuggestions);
            var tables = new[] { "customers", "orders" }.Select(name => new SqlPlanVisualizer.Core.Models.Database.TableIndexReport(
                new SqlPlanVisualizer.Core.Models.Database.DatabaseTableMetadata
                {
                    Schema = "lab",
                    Table = name,
                    RelationKind = "r",
                    HasDescendants = false,
                    RowSecurity = false,
                    Columns = [new() { Name = "id", TypeName = "int8", TypeSchema = "pg_catalog", IsNullable = false }]
                }, Array.Empty<SqlPlanVisualizer.Core.Models.Database.IndexObservation>())).ToArray();
            result.SetDatabaseMetadata(new(DateTimeOffset.UtcNow, "test", tables, []));
            var viewModel = new AnalysisSummaryViewModel(result, sql);
            var suggestion = Assert.Single(viewModel.RewriteSuggestions);
            Assert.Equal("NOT_IN_EXISTS_REWRITE", suggestion.RuleId);
            Assert.True(suggestion.RequiresRelationalMetadata);
        }

        [Fact]
        public void Summary_OffersOneCombinedCandidateAndListsRemainingFindings()
        {
            const string sql = "SELECT * FROM lab.t WHERE x + 1 = 2 AND y + 2 = 3";
            var statement = new PostgreSqlQueryService().ParseSummary(sql).Statements[0];
            var analysis = new SqlPlanVisualizer.Core.Analysis.SqlAnalysisService(new SqlPlanVisualizer.Core.Interfaces.ISqlAnalysisRule[]
            {
                new SqlPlanVisualizer.Core.Analysis.Rules.SelectStarRule(),
                new SqlPlanVisualizer.Core.Analysis.Rules.ArithmeticOnColumnRule()
            });
            var vm = new AnalysisSummaryViewModel(CreateResult(statement), sql, sqlAnalysis: analysis);
            var suggestion = Assert.Single(vm.RewriteSuggestions);
            Assert.Equal(2, suggestion.AppliedSteps.Count);
            Assert.True(suggestion.HasRemainingAnalysis);
            Assert.Equal("SELECT_STAR", Assert.Single(suggestion.RemainingFindings!).RuleId);
            Assert.Contains("x = 1", suggestion.SuggestedSql);
            Assert.Contains("y = 1", suggestion.SuggestedSql);
        }

        private static CombinedAnalysisResult CreateResult(SqlStatementSummary statement) =>
            new(new StatementPlanPair(statement, new ExecutionPlan(1, new PlanNode { NodeType = "Seq Scan" })),
                Array.Empty<SqlAnalysisFinding>(), Array.Empty<PlanAnalysisFinding>());
    }
}
