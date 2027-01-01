using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Core.Analysis
{
    /// <summary>Összegyűjti a regisztrált átírások javaslatait. Nem futtat SQL-t.</summary>
    public sealed class SqlRewriteService
    {
        public const int MaximumCombinedSteps = 256;
        private readonly IReadOnlyList<ISqlRewriteRule> _rules;

        /// <summary>A megadott sorrendben tárolja az átírási szabályokat; ez az egymásra épülő módosítások sorrendje is.</summary>
        public SqlRewriteService(IEnumerable<ISqlRewriteRule> rules)
        {
            ArgumentNullException.ThrowIfNull(rules);
            _rules = rules.ToArray();
        }

        /// <summary>Az egymásra építhető átírásokat egy közös változatba gyűjti. Minden lépés az előző eredményét vizsgálja újra.</summary>
        public SqlRewriteSuggestion? SuggestCombined(string sql, CancellationToken token = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sql);
            var steps = new List<SqlRewriteSuggestion>();
            var visited = new HashSet<string>(StringComparer.Ordinal) { sql };
            string current = sql;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var next = Suggestions(current, RewriteOutput.Automatic, token)
                    .FirstOrDefault(s => !s.IsAlternative && s.SuggestedSql != current);
                if (next is null)
                    break;
                if (next.OriginalSql != current || next.AppliedSteps.Count != 0 || string.IsNullOrWhiteSpace(next.SuggestedSql))
                    throw new InvalidOperationException("Érvénytelen átírási lépés; nem készült közös javaslat.");
                if (!visited.Add(next.SuggestedSql))
                    throw new InvalidOperationException("Az átírások ismétlődő állapothoz vezettek; nem készült közös javaslat.");
                if (steps.Count == MaximumCombinedSteps)
                    throw new InvalidOperationException("Túl sok átírási lépés; bontsd kisebb részekre a lekérdezést.");
                steps.Add(next);
                current = next.SuggestedSql;
            }
            if (steps.Count == 0)
                return null;
            if (steps.Count == 1)
                return steps[0];
            return new SqlRewriteSuggestion
            {
                RuleId = SqlRewriteSuggestion.CombinedRuleId,
                Title = $"Összevont SQL-javaslat – {steps.Count} módosítás",
                OriginalSql = sql,
                SuggestedSql = current,
                AppliedSteps = steps.AsReadOnly(),
                Explanation = string.Join("\n\n", steps.Select((step, i) => $"{i + 1}. {step.Title}\n{step.Explanation}")),
                Preconditions = string.Join("\n\n", steps.Select(s => s.Preconditions).Distinct())
            };
        }

        /// <summary>A dokumentumból kivágja a kijelölt utasítást; az összevont automatikus javaslat mellé külön alternatívákat ad.</summary>
        public IReadOnlyList<SqlRewriteSuggestion> SuggestCombinedStatement(string document, SqlStatementSummary statement, CancellationToken token = default)
        {
            var sql = GetStatementSql(document, statement);
            if (sql is null) return [];
            var combined = SuggestCombined(sql, token);
            var suggestions = new List<SqlRewriteSuggestion>();
            if (combined is not null)
                suggestions.Add(combined);
            suggestions.AddRange(Suggestions(sql, RewriteOutput.Alternative, token).Where(s => s.IsAlternative));
            return suggestions;
        }

        /// <summary>Csak a kért kimenetfajtát támogató szabályokat hívja; a lusta bejárás közben is figyeli a megszakítást.</summary>
        private IEnumerable<SqlRewriteSuggestion> Suggestions(string sql, RewriteOutput output, CancellationToken token)
        {
            foreach (var rule in _rules.Where(rule => (rule.Output & output) != 0))
            {
                token.ThrowIfCancellationRequested();
                foreach (var suggestion in rule.Suggest(sql))
                {
                    token.ThrowIfCancellationRequested();
                    yield return suggestion;
                }
                token.ThrowIfCancellationRequested();
            }
        }

        /// <summary>A parser karakterpozícióival veszi ki az utasítást; érvénytelen tartományra nincs átírható szöveg.</summary>
        private static string? GetStatementSql(string document, SqlStatementSummary statement)
        {
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(statement);
            if (statement.TextStart is not int start || start < 0 || start > document.Length ||
                statement.TextLength <= 0 || statement.TextLength > document.Length - start)
                return null;
            return document.Substring(start, statement.TextLength);
        }

        /// <summary>Minden szabály külön jelöltjét visszaadja ugyanarra az SQL-re; itt még nem építi őket egymásra.</summary>
        public IReadOnlyList<SqlRewriteSuggestion> Suggest(string sql)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sql);
            return _rules.SelectMany(rule => rule.Suggest(sql)).ToArray();
        }
    }
}
