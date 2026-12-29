namespace SqlPlanVisualizer.Core.Models.Occurrences
{
    public class NotInSubqueryOccurrence
    {
        public string ColumnName { get; set; } = string.Empty;

        public string? Qualifier { get; set; }

        public int? SourceOffset { get; set; }
    }
}
