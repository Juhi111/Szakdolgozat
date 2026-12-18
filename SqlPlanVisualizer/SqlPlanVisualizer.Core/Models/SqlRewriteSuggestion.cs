namespace SqlPlanVisualizer.Core.Models
{
    /// <summary>Egy külön ellenőrizendő SQL-változat; nem igazolja az eredmények azonosságát.</summary>
    public sealed record SqlRewriteSuggestion
    {
        public bool IsAlternative
        {
            get; init;
        }
        public int VariantNumber
        {
            get; init;
        }
        [System.Text.Json.Serialization.JsonIgnore]
        public string DisplayName => IsExperimental ? $"Kísérleti változat {VariantNumber} — " + string.Join(", ", ExperimentalChoices.Select(c => c switch { "distinct" => "DISTINCT elhagyása", "case" => "LOWER/UPPER elhagyása", "prefix" => "kezdő % elhagyása", "columns" => "SELECT * cseréje oszlopokra", _ => c }))
            : IsAlternative ? $"Mérhető alternatíva — {Title}" : $"Automatikus javaslat — {(AppliedSteps.Count == 0 ? 1 : AppliedSteps.Count)} módosítás: {Title}";
        public bool IsExperimental
        {
            get; init;
        }
        public SqlRewriteSuggestion? ExperimentalBase
        {
            get; init;
        }
        public IReadOnlyList<string> ExperimentalChoices { get; init; } = Array.Empty<string>();
        public string ExperimentalColumns { get; init; } = "";
        public IReadOnlyList<SqlAnalysisFinding>? RemainingFindings
        {
            get; init;
        }
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasRemainingAnalysis => RemainingFindings is not null;
        [System.Text.Json.Serialization.JsonIgnore]
        public string RemainingFindingsText => RemainingFindings is null ? string.Empty : RemainingFindings.Count == 0
            ? "A javasolt SQL-ben a jelenlegi formai szabályok nem jeleztek további találatot."
            : "Megmaradó megfigyelések – az alábbi részek változatlanok maradtak:\n" +
                string.Join("\n", RemainingFindings.GroupBy(f => f.RuleId).Select(g => $"• {g.First().Title} ({g.Count()}): {RemainingReason(g.Key)}"));
        private static string RemainingReason(string ruleId) => ruleId switch
        {
            "SELECT_STAR" => "A szükséges oszlopokat neked kell kiválasztanod.",
            "LIMIT_WITHOUT_ORDER" => "A kívánt sorrendet nem lehet automatikusan eldönteni.",
            "LEADING_WILDCARD_SEARCH" => "A kezdő helyettesítő karakter elhagyása megváltoztatná a keresés jelentését.",
            "CONCATENATION_IN_PREDICATE" => "Az összefűzött érték keresése nem cserélhető általánosan külön oszlopok keresésére.",
            "FUNCTION_ON_COLUMN" => "A függvény eredménye része a feltételnek; egyszerű elhagyása megváltoztathatná az eredményt.",
            "DISTINCT_USAGE" => "A DISTINCT elhagyásához ebben az alakban nem sikerült igazolni az egyediséget a kulcsadatokból.",
            _ => "Erre az alakra nincs igazolt automatikus átírás; a megfigyelés javaslatát külön vizsgáld meg."
        };
        public const string CombinedRuleId = "COMBINED_REWRITE";
        public IReadOnlyList<SqlRewriteSuggestion> AppliedSteps { get; init; } = Array.Empty<SqlRewriteSuggestion>();
        [System.Text.Json.Serialization.JsonIgnore]
        public string AppliedChanges => AppliedSteps.Count == 0 ? Title : string.Join("\n", AppliedSteps.Select((step, i) => $"{i + 1}. {step.Title}"));
        public SqlPlanVisualizer.Core.Models.Database.RewriteMetadataRequirement? MetadataRequirement
        {
            get; init;
        }
        public bool RequiresRelationalMetadata
        {
            get; init;
        }
        public required string RuleId
        {
            get; init;
        }
        public required string Title
        {
            get; init;
        }
        public required string OriginalSql
        {
            get; init;
        }
        public required string SuggestedSql
        {
            get; init;
        }
        public required string Explanation
        {
            get; init;
        }
        public required string Preconditions
        {
            get; init;
        }
        [System.Text.Json.Serialization.JsonIgnore]
        public IReadOnlyList<SqlRewriteExplanation> ExplanationSteps => SqlRewriteExplanations.Describe(this);
        [System.Text.Json.Serialization.JsonIgnore]
        public string BriefExplanation => SqlRewriteExplanations.Brief(this);
        [System.Text.Json.Serialization.JsonIgnore]
        public string UserCheck => SqlRewriteExplanations.Checks(this);
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasUserCheck => !string.IsNullOrWhiteSpace(UserCheck);
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasDetailedExplanation => !string.IsNullOrWhiteSpace(Explanation) && !string.Equals(BriefExplanation.Trim(), Explanation.Trim(), StringComparison.Ordinal);
    }
}
