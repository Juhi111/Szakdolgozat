using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.History;
using SqlPlanVisualizer.Infrastructure.FileSystem;

namespace SqlPlanVisualizer.Desktop.ViewModels;

public enum AnalysisSource { Live, Routine, Batch, Offline, History }

/// <summary>Az együtt érvényes elemzési adatok és előzményük egyetlen tulajdonosa.</summary>
internal sealed class AnalysisWorkspace
{
    public CombinedAnalysisResult? Original { get; private set; }
    public CombinedAnalysisResult? Suggested { get; private set; }
    public SqlRewriteComparison? Comparison { get; private set; }
    public string? Sql { get; set; }
    public AnalysisSource Source { get; private set; }
    public bool IsSqlOnly { get; private set; }
    private string? _label;

    public void Publish(CombinedAnalysisResult original, string? sql, AnalysisSource source,
        bool sqlOnly = false, SqlRewriteComparison? comparison = null, CombinedAnalysisResult? suggested = null, string? label = null)
    {
        Original = original; Sql = sql; Source = source; IsSqlOnly = sqlOnly;
        Comparison = comparison; Suggested = suggested; _label = label;
    }

    public void Clear(AnalysisSource? source = null)
    {
        Original = Suggested = null; Comparison = null; Sql = _label = null; IsSqlOnly = false;
        if (source is { } value) Source = value;
    }

    public AnalysisHistoryEntry? Capture(bool includeSources)
    {
        if (Original is null) return null;
        string label = _label ?? (Source switch
        {
            AnalysisSource.Routine => "Rutin elemzése",
            AnalysisSource.Batch => "Rutin SELECT-jének mérése",
            AnalysisSource.Offline => "Offline elemzés: " + Original.Pair.Plan.Origin?.FileName,
            AnalysisSource.History => "Újra megnyitott előzmény",
            _ => IsSqlOnly ? "SQL-elemzés" : Comparison is not null ? "SQL-változatok összehasonlítása" : "Végrehajtási terv elemzése"
        });
        return HistorySnapshot.Capture(Original, Sql, includeSources, Comparison, label, Suggested, IsSqlOnly);
    }
}
