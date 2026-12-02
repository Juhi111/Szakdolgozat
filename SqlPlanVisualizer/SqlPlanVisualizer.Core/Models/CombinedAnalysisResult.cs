namespace SqlPlanVisualizer.Core.Models
{
    /// <summary>
    /// Egy összepárosított SQL-utasítás és végrehajtási terv elemzési eredményeit tárolja.
    /// </summary>
    public class CombinedAnalysisResult
    {
        /// <summary>
        /// Az SQL és a terv összekapcsolásából származó megállapítások.
        /// </summary>
        public bool IsOffline
        {
            get; set;
        }
        public bool GeneralReviewRequested
        {
            get; set;
        }
        public string? GeneralReviewSchema
        {
            get; set;
        }
        public List<CombinedAnalysisFinding> CombinedFindings { get; } = new();

        public CombinedAnalysisResult(
            StatementPlanPair pair,
            IEnumerable<SqlAnalysisFinding> sqlFindings,
            IEnumerable<PlanAnalysisFinding> planFindings)
        {
            ArgumentNullException.ThrowIfNull(pair);
            ArgumentNullException.ThrowIfNull(sqlFindings);
            ArgumentNullException.ThrowIfNull(planFindings);

            Pair = pair;
            SqlFindings = sqlFindings.ToList().AsReadOnly();
            PlanFindings = planFindings.ToList().AsReadOnly();
        }

        public SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot? IndexAssessment
        {
            get; private set;
        }

        public void SetIndexAssessment(SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            IndexAssessment = snapshot;
        }

        public SqlPlanVisualizer.Core.Models.Database.IndexMetadataReport? DatabaseMetadata
        {
            get; private set;
        }
        public void SetDatabaseMetadata(SqlPlanVisualizer.Core.Models.Database.IndexMetadataReport report)
        {
            ArgumentNullException.ThrowIfNull(report);
            DatabaseMetadata = report;
            SetIndexAssessment(SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot.Capture(report));
        }
        public StatementPlanPair Pair
        {
            get;
        }
        public IReadOnlyList<SqlAnalysisFinding> SqlFindings
        {
            get;
        }
        public IReadOnlyList<PlanAnalysisFinding> PlanFindings
        {
            get;
        }

        public double? PlanningTime => Pair.Plan.PlanningTime;
        public double? ExecutionTime => Pair.Plan.ExecutionTime;
    }
}
