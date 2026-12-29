using System.Collections.Generic;

namespace SqlPlanVisualizer.Core.Models.Occurrences
{
    public class ConcatenationOccurrence
    {
        public List<string> ColumnReferences { get; set; } = new();

        public int? SourceOffset { get; set; }
    }
}
