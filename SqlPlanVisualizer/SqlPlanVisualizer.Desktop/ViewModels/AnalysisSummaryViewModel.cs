using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Desktop.Commands;
using SqlPlanVisualizer.Desktop.Services;
using System.Windows.Input;

namespace SqlPlanVisualizer.Desktop.ViewModels
{
    /// <summary>
    /// Egy elkészült összegzés adatait biztosítja az eredményablaknak.
    /// </summary>
    public class AnalysisSummaryViewModel : ViewModelBase
    {

        private readonly PdfExportService pdfExportService = new();

        public bool IsOnline => !Result.IsOffline;
        public string WorkflowNotice => Result.IsOffline ? "Offline eredmény — betöltött fájlok elemzése, adatbázis-lekérés és futtatás nélkül." : "Adatbázisos elemzési eredmény.";
        public DatabaseReviewViewModel DatabaseReview
        {
            get;
        }
        public ExperimentalRewriteViewModel? Experimental
        {
            get;
        }
        public ICommand SaveResultToPdf
        {
            get;
        }

        public AnalysisSummaryViewModel(CombinedAnalysisResult result, string? analyzedSql = null, DatabaseSession? session = null, SqlRewriteComparisonService? comparisonService = null, SqlAnalysisService? sqlAnalysis = null)
        {
            ArgumentNullException.ThrowIfNull(result);
            Result = result;
            if (result.IsOffline)
            {
                session = null;
                comparisonService = null;
            }
            DatabaseReview = new DatabaseReviewViewModel(session, result.GeneralReviewSchema);
            if (Configuration.FeatureAvailability.GeneralDatabaseReview && !result.IsOffline && result.GeneralReviewRequested)
                _ = DatabaseReview.LoadAsync();
            var statement = result.Pair.Statement;
            AnalyzedStatementSql = analyzedSql is not null && statement.TextStart is int start && start >= 0 && statement.TextLength > 0 && start <= analyzedSql.Length - statement.TextLength
                ? analyzedSql.Substring(start, statement.TextLength) : null;
            IndexMetadata = new IndexMetadataViewModel(result, session);
            IndexMetadata.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IndexMetadata.Report))
                {
                    OnPropertyChanged(nameof(IndexAssessment));
                    OnPropertyChanged(nameof(IndexAssessmentStatus));
                }
            };
            if (analyzedSql is not null)
            {
                try
                {
                    var rewrites = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault(result.DatabaseMetadata?.Tables.Select(t => t.Metadata)));
                    RewriteSuggestions = new(rewrites.SuggestCombinedStatement(analyzedSql, result.Pair.Statement));
                    if (sqlAnalysis is not null)
                        RewriteSuggestions = new(RewriteSuggestions.Select(suggestion =>
                        {
                            var summary = new PostgreSqlQueryService().ParseSummary(suggestion.SuggestedSql);
                            if (!summary.IsSuccess)
                                throw new FormatException("A javasolt SQL nem dolgozható fel.");
                            return suggestion with
                            {
                                RemainingFindings = sqlAnalysis.Analyze(summary.Statements).AsReadOnly()
                            };
                        }).ToArray());
                }
                catch (InvalidOperationException ex)
                {
                    RewriteStatus = ex.Message;
                }
                catch (FormatException)
                {
                    RewriteStatus = "Az SQL átírási javaslatai nem készültek el: a forrás nem dolgozható fel.";
                }
            }
            if (session is not null && comparisonService is not null)
                RewriteComparison = new RewriteComparisonViewModel(result, RewriteSuggestions, session, comparisonService);
            if (!string.IsNullOrWhiteSpace(AnalyzedStatementSql))
                Experimental = new ExperimentalRewriteViewModel(AnalyzedStatementSql, RewriteSuggestions.FirstOrDefault(s => !s.IsAlternative), suggestion =>
                {
                    if (RewriteComparison?.IsBusy == true)
                        throw new InvalidOperationException("Várd meg vagy szakítsd meg a folyamatban lévő mérést.");
                    if (sqlAnalysis is not null)
                    {
                        var summary = new PostgreSqlQueryService().ParseSummary(suggestion.SuggestedSql);
                        suggestion = suggestion with
                        {
                            RemainingFindings = sqlAnalysis.Analyze(summary.Statements).AsReadOnly()
                        };
                    }
                    suggestion = suggestion with
                    {
                        VariantNumber = RewriteSuggestions.Count(s => s.IsExperimental) + 1
                    };
                    RewriteSuggestions.Add(suggestion);
                    OnPropertyChanged(nameof(RewriteHeader));
                    if (RewriteComparison is not null)
                        RewriteComparison.SelectedSuggestion = suggestion;
                }, RewriteSuggestions.FirstOrDefault(s => !s.IsAlternative)?.RemainingFindings ?? result.SqlFindings.ToArray());
            SaveResultToPdf = new AsyncRelayCommand(SaveToPdf);
        }

        public SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot? IndexAssessment => Result.IndexAssessment;
        public string IndexAssessmentStatus => IndexAssessment is null ? SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot.NotChecked : IndexAssessment.Guidance;
        public IndexMetadataViewModel IndexMetadata
        {
            get;
        }
        public RewriteComparisonViewModel? RewriteComparison
        {
            get;
        }
        public string? AnalyzedStatementSql
        {
            get;
        }
        public CombinedAnalysisResult Result
        {
            get;
        }
        public System.Collections.ObjectModel.ObservableCollection<SqlRewriteSuggestion> RewriteSuggestions { get; } = new();
        public string RewriteStatus { get; } = "Ehhez az utasításhoz jelenleg nincs támogatott átírási javaslat.";
        public string RewriteHeader => $"SQL-javítási javaslatok ({RewriteSuggestions.Count})";

        public IReadOnlyList<OverviewItem> Overview => AnalysisOverview.Create(new AnalysisHistoryMapper().Map(Result, false, null, null));
        public IReadOnlyList<OverviewItem> SqlOverview => Overview.Where(i => i.IsSqlObservation).ToArray();
        public IReadOnlyList<OverviewItem> PlanOverview => Overview.Where(i => !i.IsSqlObservation).ToArray();
        public bool HasPlanOverview => PlanOverview.Count > 0;
        public bool HasSqlOverview => SqlOverview.Count > 0;
        public bool HasSql => Result.Pair.Statement.StatementIndex > 0;
        public string OverviewText => AnalysisOverview.Describe(new AnalysisHistoryMapper().Map(Result, false, null, null));

        public string PairDescription =>
            (HasSql ? $"{Result.Pair.Statement.StatementIndex}. SQL-utasítás – " : "Önálló tervelemzés – ") +
            $"{Result.Pair.Plan.PlanIndex}. végrehajtási terv";

        public string PlanOriginText => Result.Pair.Plan.Origin?.Description ?? "A terv eredete nem ismert.";

        public string PlanningTimeText => Result.PlanningTime is double time
            ? $"{time:N2} ms"
            : "Nincs adat";

        public string ExecutionTimeText => Result.ExecutionTime is double time
            ? $"{time:N2} ms"
            : "Nincs adat";

        public string SqlFindingsHeader =>
            $"SQL-találatok ({Result.SqlFindings.Count})";

        public string PlanFindingsHeader =>
            $"Tervtalálatok ({Result.PlanFindings.Count})";

        private Task SaveToPdf()
        {
            return pdfExportService.ExportAnalysisSummaryToPdfAsync(Result, RewriteComparison?.Comparison);
        }
    }
}
