namespace SqlPlanVisualizer.Core.Models.Occurrences
{
    public class NotInWithNullLiteralOccurrence
    {
        public string Location { get; set; } = string.Empty;
        public int? SourceOffset
        {
            get; set;
        }
    }
}
