using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Interfaces;

public interface IAnalysisHistoryRecorder
{
    Task<bool> SaveAsync(CombinedAnalysisResult result, string? sql, string? json);
}

public interface ITextFileReader
{
    Task<string> ReadAsync(string path);
}
