namespace SqlPlanVisualizer.Core.Models.Occurrences
{
    public class OptionalParameterFilterOccurrence
    {
        public int ParameterNumber { get; set; }

        public string ColumnName { get; set; } = string.Empty;

        public string? Qualifier { get; set; }

        public int? SourceOffset { get; set; }
    }
}
