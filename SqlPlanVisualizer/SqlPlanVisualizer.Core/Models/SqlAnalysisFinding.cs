namespace SqlPlanVisualizer.Core.Models
{
    /// <summary>
    /// Egy elemzési szabály találatát tárolja az érintett utasítás sorszámával,
    /// a szabály azonosítójával, a leírással és a javaslattal.
    /// A forráspozíció segíti az érintett SQL-rész kijelölését a felületen.
    /// </summary>
    public class SqlAnalysisFinding
    {
        public SqlAnalysisFinding Snapshot() => new()
        {
            StatementIndex = StatementIndex, RuleId = RuleId, Title = Title, Description = Description,
            Recommendation = Recommendation, SourceOffset = SourceOffset, Assessment = Assessment?.Snapshot()
        };

        public FindingAssessment? Assessment
        {
            get; set;
        }
        [System.Text.Json.Serialization.JsonIgnore]
        public SqlPlanVisualizer.Core.Analysis.RuleDescriptor? RuleDefinition => SqlPlanVisualizer.Core.Analysis.RuleCatalog.Find(RuleId);

        [System.Text.Json.Serialization.JsonIgnore]
        public string Brief => SqlPlanVisualizer.Core.Analysis.FindingTextCatalog.Get(RuleId, Description, Recommendation).Summary;
        [System.Text.Json.Serialization.JsonIgnore]
        public string NextStep => SqlPlanVisualizer.Core.Analysis.FindingTextCatalog.Get(RuleId, Description, Recommendation).NextStep;

        public int StatementIndex
        {
            get; set;
        }
        public string RuleId { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Recommendation { get; set; } = string.Empty;
        public int? SourceOffset
        {
            get; set;
        }
    }
}
