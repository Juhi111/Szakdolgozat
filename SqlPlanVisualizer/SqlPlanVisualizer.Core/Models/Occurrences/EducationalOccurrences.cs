namespace SqlPlanVisualizer.Core.Models.Occurrences;
public sealed record DateTruncOccurrence(string Part, string Column, int? SourceOffset);
public sealed record CorrelatedScalarOccurrence(int TargetIndex, int TargetCount, int? SourceOffset);
