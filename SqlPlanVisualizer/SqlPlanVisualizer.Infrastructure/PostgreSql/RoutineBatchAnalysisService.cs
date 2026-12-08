using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

public sealed record RoutineBatchCandidate(RoutineSource Source, int SelectNumber, RoutineSqlPreparation Preparation, IReadOnlyList<SqlRewriteSuggestion> Suggestions);
public sealed record RoutineBatchSkip(string Signature, string Reason);
public sealed record RoutineBatchScanResult(int RoutineCount, int SelectCount, IReadOnlyList<RoutineBatchCandidate> Candidates, IReadOnlyList<RoutineBatchSkip> Skipped);

/// <summary>A katalógusból kapott szövegek statikus feldolgozása; nincs adatbázis-végrehajtás.</summary>
public sealed class RoutineBatchAnalysisService(SqlRewriteService rewrite)
{
    public RoutineBatchScanResult Scan(IReadOnlyList<RoutineSource> sources, CancellationToken token = default)
    {
        var candidates = new List<RoutineBatchCandidate>();
        var skipped = new List<RoutineBatchSkip>();
        int selectCount = 0;
        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            var extraction = RoutineSelectExtractor.Extract(source.Definition);
            if (extraction.SkipReason is { } reason) skipped.Add(new(source.Routine.Signature, reason));
            foreach (var select in extraction.Selects)
            {
                token.ThrowIfCancellationRequested(); selectCount++;
                try
                {
                    var suggestions = Suggest(select.Preparation.BodySql);
                    if (suggestions.Count > 0) candidates.Add(new(source, select.Number, select.Preparation, suggestions));
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException)
                {
                    skipped.Add(new(source.Routine.Signature + $" · SELECT {select.Number}", ex.Message));
                }
            }
        }
        return new(sources.Count, selectCount, candidates, skipped);
    }

    public IReadOnlyList<SqlRewriteSuggestion> Suggest(string sql)
    {
        new ExplainQueryValidator().Validate(sql);
        var suggestions = new List<SqlRewriteSuggestion>();
        if (rewrite.SuggestCombined(sql) is { } combined) suggestions.Add(combined);
        suggestions.AddRange(rewrite.Suggest(sql).Where(s => s.IsAlternative));
        return suggestions;
    }
}
