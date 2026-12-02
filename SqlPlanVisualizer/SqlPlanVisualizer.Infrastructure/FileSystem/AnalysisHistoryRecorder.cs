using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.FileSystem;

public sealed class AnalysisHistoryRecorder(UserSettingsService settings, AnalysisHistoryService history, AnalysisHistoryMapper mapper) : IAnalysisHistoryRecorder
{
    public async Task<bool> SaveAsync(CombinedAnalysisResult result, string? sql, string? json)
    {
        var options = await settings.LoadAsync();
        if (!options.SaveAnalysisHistory)
            return false;
        var entry = mapper.Map(result, options.IncludeSourceFiles, sql, json);
        await history.SaveAsync(entry, options.HistoryDirectory);
        return true;
    }
}
