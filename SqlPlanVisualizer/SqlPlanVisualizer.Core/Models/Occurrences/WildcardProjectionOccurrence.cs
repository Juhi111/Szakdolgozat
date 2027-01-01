namespace SqlPlanVisualizer.Core.Models.Occurrences
{
    public class WildcardProjectionOccurrence
    {
        public string? Qualifier { get; set; } = string.Empty;
        public int? SourceOffset { get; set; }
    }
}
