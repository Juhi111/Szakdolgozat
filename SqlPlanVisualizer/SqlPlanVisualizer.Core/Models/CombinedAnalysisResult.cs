namespace SqlPlanVisualizer.Core.Models
{
    /// <summary>
    /// Egy összepárosított SQL-utasítás és végrehajtási terv elemzési eredményeit tárolja.
    /// </summary>
    public class CombinedAnalysisResult
    {
        // Offline eredménynél nincs élő kapcsolatból ellenőrzött adatbázis-környezet.
        public bool IsOffline { get; set; }
        /// <summary>Az SQL és a terv összekapcsolásából származó megállapítások.</summary>
        public List<CombinedAnalysisFinding> CombinedFindings { get; } = new();

        /// <summary>Az SQL–terv pár mellé másolt, csak olvasható listákban rögzíti a hozzá tartozó alapmegállapításokat.</summary>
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

        public SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot? IndexAssessment { get; private set; }

        /// <summary>Visszaolvasott előzménynél a már eltárolt értékelési pillanatképet kapcsolja az elemzéshez.</summary>
        public void SetIndexAssessment(SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            IndexAssessment = snapshot;
        }

        /// <summary>A konkrét SQL-előforduláshoz kapcsolt metaadatokat a megosztott találat módosítása nélkül adja vissza.</summary>
        public FindingAssessment? GetSqlFindingAssessment(SqlAnalysisFinding finding)
        {
            ArgumentNullException.ThrowIfNull(finding);
            if (finding.SourceOffset is not int offset || offset < 0 || !SqlFindings.Contains(finding) || IndexAssessment is null)
                return finding.Assessment;
            var linked = IndexAssessment.Items.Where(i => i.RelatedSqlRuleId == finding.RuleId && i.SqlSourceOffset == offset).ToArray();
            if (linked.Length == 0) return finding.Assessment;
            var original = finding.Assessment;
            return new FindingAssessment
            {
                Confidence = original?.Confidence ?? EvidenceConfidence.Observation,
                SourceOffset = offset,
                NodePath = original?.NodePath,
                InclusiveTimePerLoopMs = original?.InclusiveTimePerLoopMs,
                Evidence = (original?.Evidence ?? [new(EvidenceSource.SqlSyntax, finding.Description)])
                    .Concat(linked.Select(i => new FindingEvidence(EvidenceSource.DatabaseMetadata, $"{i.Table}: {i.Title}. {i.Description}"))).Distinct().ToList()
            };
        }

        public SqlPlanVisualizer.Core.Models.Database.IndexMetadataReport? DatabaseMetadata { get; private set; }
        /// <summary>A teljes élő metaadatjelentést és annak menthető értékelési pillanatképét együtt állítja be.</summary>
        public void SetDatabaseMetadata(SqlPlanVisualizer.Core.Models.Database.IndexMetadataReport report)
        {
            ArgumentNullException.ThrowIfNull(report);
            DatabaseMetadata = report;
            SetIndexAssessment(SqlPlanVisualizer.Core.Models.Database.IndexAssessmentSnapshot.Capture(report));
        }
        public StatementPlanPair Pair { get; }
        public IReadOnlyList<SqlAnalysisFinding> SqlFindings { get; }
        public IReadOnlyList<PlanAnalysisFinding> PlanFindings { get; }

        public double? PlanningTime => Pair.Plan.PlanningTime;
        public double? ExecutionTime => Pair.Plan.ExecutionTime;
    }
}
