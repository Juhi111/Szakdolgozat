using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Analysis;

public enum RuleFamily
{
    Predicates, Joins, Aggregation, Subqueries, Duplicates, Cte, Syntax, Projection, Ordering, Indexes, Plan, Multiple
}

/// <summary>A szabály alkalmazásának módja, nem a gyorsulás vagy az eredményegyezés igazolása.</summary>
public enum RuleApplication
{
    Automatic, Conditional, Alternative, Experimental, Diagnostic, Composite
}

public enum OfflineRewriteAvailability
{
    Available, TypeUnverified, ProjectionDependent, MetadataRequired, NotOffered
}

public sealed record RuleClassification(string RuleId, RuleFamily Family, RuleApplication Application,
    OfflineRewriteAvailability Offline = OfflineRewriteAvailability.NotOffered,
    RewriteTypeRequirement? RequiredType = null, bool RequiresRelationalMetadata = false)
{
    public string FamilyName => RuleCatalog.FamilyName(Family);
    public string ApplicationName => RuleCatalog.ApplicationName(Application);
    public bool CanSuggestOffline => Offline is OfflineRewriteAvailability.Available or OfflineRewriteAvailability.TypeUnverified or OfflineRewriteAvailability.ProjectionDependent;
    public string OfflineDescription => Offline switch
    {
        OfflineRewriteAvailability.Available => "Offline is javasolható; eredményegyezés és gyorsulás nincs mérve.",
        OfflineRewriteAvailability.TypeUnverified => "Offline feltételes javaslat: az oszloptípus és az eredményegyezés nincs ellenőrizve.",
        OfflineRewriteAvailability.ProjectionDependent => "Offline csak feloldható, explicit kimenettel javasolható; a csillag kibontásához metaadat kell.",
        OfflineRewriteAvailability.MetadataRequired => "Az átíráshoz adatbázis-metaadat szükséges; offline nem készül.",
        _ => Application == RuleApplication.Diagnostic ? "Megfigyelés; önmagában nem generál SQL-átírást."
            : Application == RuleApplication.Composite ? "A lépések feltételei külön érvényesek."
            : "Az offline felület nem kínálja ezt a felhasználói választást."
    };
    public bool IsEngineRule => Application is RuleApplication.Automatic or RuleApplication.Conditional or RuleApplication.Alternative;
}

/// <summary>A közös szabálykatalógus besorolásai. A motor sorrendje változatlan; a mérési feltételeket nem helyettesítjük címkékkel.</summary>
public static partial class RuleCatalog
{
    // A sorrend a meglévő SqlRewriteRuleFactory alkalmazási sorrendje.
    public static IReadOnlyList<RuleClassification> EngineRewrites { get; } = Array.AsReadOnly(new[]
    {
        Typed("ARITHMETIC_EQUALITY_REWRITE", RuleFamily.Predicates, RewriteTypeRequirement.IntegerOrNumeric),
        Automatic("COUNT_EXISTENCE_REWRITE", RuleFamily.Subqueries),
        Typed("LIKE_LITERAL_REWRITE", RuleFamily.Predicates, RewriteTypeRequirement.Text),
        Typed("BOOLEAN_CASE_REWRITE", RuleFamily.Syntax, RewriteTypeRequirement.Boolean),
        Typed("DATE_CAST_RANGE_REWRITE", RuleFamily.Predicates, RewriteTypeRequirement.DateTimestampOrTimestampTz),
        Typed("YEAR_RANGE_REWRITE", RuleFamily.Predicates, RewriteTypeRequirement.DateTimestampOrTimestampTz),
        Typed("DATE_TRUNC_RANGE_REWRITE", RuleFamily.Predicates, RewriteTypeRequirement.Timestamp),
        Typed("TO_CHAR_DATE_RANGE_REWRITE", RuleFamily.Predicates, RewriteTypeRequirement.Timestamp),
        Automatic("HAVING_GROUP_KEY_REWRITE", RuleFamily.Aggregation),
        Automatic("OR_TO_IN_REWRITE", RuleFamily.Syntax),
        Automatic("SINGLETON_IN_REWRITE", RuleFamily.Syntax),
        Automatic("DUPLICATE_IN_REWRITE", RuleFamily.Syntax),
        Relational("NOT_IN_EXISTS_REWRITE", RuleFamily.Subqueries),
        Relational("LEFT_JOIN_ANTI_REWRITE", RuleFamily.Joins),
        Relational("REDUNDANT_DISTINCT_REWRITE", RuleFamily.Duplicates),
        Relational("DISTINCT_JOIN_EXISTS_REWRITE", RuleFamily.Joins),
        Automatic("AGGREGATE_FILTER_REWRITE", RuleFamily.Aggregation),
        Relational("REDUNDANT_GROUP_BY_REWRITE", RuleFamily.Aggregation),
        Automatic("INNER_ORDER_BY_REWRITE", RuleFamily.Ordering),
        Relational("DISJOINT_UNION_ALL_REWRITE", RuleFamily.Duplicates),
        new RuleClassification("CTE_INLINING_REWRITE", RuleFamily.Cte, RuleApplication.Alternative, OfflineRewriteAvailability.Available),
        new RuleClassification("PREAGGREGATE_JOIN_REWRITE", RuleFamily.Aggregation, RuleApplication.Alternative, OfflineRewriteAvailability.MetadataRequired, RequiresRelationalMetadata: true),
        new RuleClassification("SCALAR_AGGREGATE_JOIN_REWRITE", RuleFamily.Subqueries, RuleApplication.Alternative, OfflineRewriteAvailability.MetadataRequired, RequiresRelationalMetadata: true),
        Relational("COALESCE_FILTER_REWRITE", RuleFamily.Predicates),
        Automatic("GROUPED_DISTINCT_REWRITE", RuleFamily.Duplicates),
        Automatic("EXISTS_SIMPLIFICATION_REWRITE", RuleFamily.Subqueries),
        Relational("MERGE_IN_REWRITE", RuleFamily.Predicates),
        Relational("LEFT_JOIN_INNER_REWRITE", RuleFamily.Joins),
        Automatic("AND_TO_NOT_IN_REWRITE", RuleFamily.Predicates),
        Automatic("DUPLICATE_ORDER_BY_REWRITE", RuleFamily.Ordering),
        Automatic("COUNT_CONSTANT_REWRITE", RuleFamily.Aggregation),
        new RuleClassification("DISTINCT_ROW_NUMBER_REWRITE", RuleFamily.Duplicates, RuleApplication.Alternative, OfflineRewriteAvailability.ProjectionDependent)
    });

    private static RuleClassification Automatic(string id, RuleFamily family) => new(id, family, RuleApplication.Automatic, OfflineRewriteAvailability.Available);
    private static RuleClassification Typed(string id, RuleFamily family, RewriteTypeRequirement type) =>
        new(id, family, RuleApplication.Conditional, OfflineRewriteAvailability.TypeUnverified, type);
    private static RuleClassification Relational(string id, RuleFamily family) =>
        new(id, family, RuleApplication.Conditional, OfflineRewriteAvailability.MetadataRequired, RequiresRelationalMetadata: true);

    public static IReadOnlyList<RuleClassification> Classifications { get; } = BuildClassifications();
    private static readonly IReadOnlyDictionary<string, RuleClassification> ById = Classifications.ToDictionary(rule => rule.RuleId, StringComparer.Ordinal);
    public static RuleClassification? Classify(string? id) => id is not null && ById.TryGetValue(id, out var item) ? item : null;

    private static IReadOnlyList<RuleClassification> BuildClassifications()
    {
        var items = EngineRewrites.ToList();
        items.AddRange(new RuleClassification[]
        {
            new("EXPERIMENTAL_DISTINCT_REWRITE", RuleFamily.Duplicates, RuleApplication.Experimental),
            new("EXPERIMENTAL_CASE_REWRITE", RuleFamily.Predicates, RuleApplication.Experimental),
            new("EXPERIMENTAL_PREFIX_REWRITE", RuleFamily.Predicates, RuleApplication.Experimental),
            new("EXPERIMENTAL_COLUMNS_REWRITE", RuleFamily.Projection, RuleApplication.Experimental),
            new("EXPERIMENTAL_REWRITE", RuleFamily.Multiple, RuleApplication.Experimental),
            new("COMBINED_REWRITE", RuleFamily.Multiple, RuleApplication.Composite)
        });
        void Observe(RuleFamily family, params string[] ids) => items.AddRange(ids.Select(id => new RuleClassification(id, family, RuleApplication.Diagnostic)));
        Observe(RuleFamily.Predicates, "INTEGER_DIVISION", "NULL_COMPARISON", "LIKE_WITHOUT_WILDCARD", "LEADING_WILDCARD_SEARCH", "FUNCTION_ON_COLUMN", "CAST_ON_COLUMN",
            "ARITHMETIC_ON_COLUMN", "NOT_IN_WITH_NULL_LITERAL", "DATE_CAST_IN_PREDICATE", "YEAR_EXTRACTION_IN_PREDICATE", "DATE_TRUNC_IN_PREDICATE",
            "TIMESTAMP_BETWEEN_BOUNDARY", "CONCATENATION_IN_PREDICATE", "TEXT_CAST_IN_PREDICATE", "OPTIONAL_PARAMETER_FILTER", "CASE_IN_PREDICATE",
            "HIGH_FILTER_REMOVAL", "FUNCTION_FILTER_WITH_HIGH_REMOVAL", "LEADING_WILDCARD_WITH_HIGH_REMOVAL", "LIKE_WITHOUT_WILDCARD_WITH_HIGH_REMOVAL",
            "CAST_FILTER_WITH_HIGH_REMOVAL", "ARITHMETIC_FILTER_WITH_HIGH_REMOVAL", "YEAR_EXTRACTION_WITH_HIGH_REMOVAL", "CONCATENATION_WITH_HIGH_REMOVAL",
            "OPTIONAL_PARAMETER_WITH_HIGH_REMOVAL", "CASE_FILTER_WITH_HIGH_REMOVAL");
        Observe(RuleFamily.Joins, "LEFT_JOIN_NULL_REJECTING_FILTER", "POSSIBLE_CARTESIAN_PRODUCT", "NATURAL_JOIN_USAGE", "HASH_MULTIPLE_BATCHES", "HIGH_JOIN_FILTER_REMOVAL");
        Observe(RuleFamily.Aggregation, "COUNT_AFTER_LEFT_JOIN", "COUNT_CASE_NON_NULL", "UNORDERED_AGGREGATE", "ROW_FILTER_IN_HAVING", "HAVING_FILTER_WITH_HIGH_REMOVAL", "HASH_AGGREGATE_SPILL", "GROUP_BY_WITH_SPILL");
        Observe(RuleFamily.Subqueries, "NOT_IN_SUBQUERY", "COUNT_FOR_EXISTENCE", "CORRELATED_SCALAR_SUBQUERY", "REPEATED_SUBPLAN", "CORRELATED_SCALAR_WITH_REPEATED_SUBPLAN");
        Observe(RuleFamily.Duplicates, "DISTINCT_USAGE", "DISTINCT_ON_NO_TIEBREAKER", "DISTINCT_WITH_SPILL", "UNION_DEDUPLICATION", "UNION_WITH_SPILL");
        Observe(RuleFamily.Cte, "CTE_LATE_FILTER");
        Observe(RuleFamily.Syntax, "OR_EQUALITY_CHAIN", "SINGLETON_IN", "DUPLICATE_IN_VALUES");
        Observe(RuleFamily.Projection, "SELECT_STAR");
        Observe(RuleFamily.Ordering, "LIMIT_WITHOUT_ORDER", "LARGE_OFFSET", "RANDOM_ORDERING", "LARGE_SORT_FOR_LIMIT", "SORT_SPILL",
            "ORDERED_LIMIT_WITH_LARGE_SORT", "LARGE_OFFSET_WITH_LARGE_SORT", "ORDER_BY_WITH_SORT_SPILL", "RANDOM_ORDERING_WITH_SPILL");
        Observe(RuleFamily.Indexes, "TRIGRAM_SEARCH_CANDIDATE", "FOREIGN_KEY_INDEX_CANDIDATE", "LOSSY_BITMAP_HEAP_SCAN", "HIGH_HEAP_FETCHES", "HIGH_INDEX_RECHECK_REMOVAL");
        Observe(RuleFamily.Plan, "ROW_ESTIMATE_MISMATCH", "REPEATED_SEQUENTIAL_SCAN", "PARALLEL_WORKER_SHORTAGE", "INTERMEDIATE_STORAGE_SPILL", "HIGH_PLANNING_SHARE", "HIGH_JIT_SHARE");
        return items.AsReadOnly();
    }

    public static string FamilyName(RuleFamily family) => family switch
    {
        RuleFamily.Predicates => "Szűrési feltételek",
        RuleFamily.Joins => "Táblakapcsolatok",
        RuleFamily.Aggregation => "Aggregáció és csoportosítás",
        RuleFamily.Subqueries => "Allekérdezések",
        RuleFamily.Duplicates => "Egyediség és duplikációk",
        RuleFamily.Cte => "CTE és lekérdezésszerkezet",
        RuleFamily.Syntax => "Formai egyszerűsítések",
        RuleFamily.Projection => "Kimeneti oszlopok",
        RuleFamily.Ordering => "Rendezés és lapozás",
        RuleFamily.Indexes => "Indexek és beolvasás",
        RuleFamily.Plan => "Végrehajtási erőforrások és becslések",
        RuleFamily.Multiple => "Összevont változatok",
        _ => family.ToString()
    };

    public static string ApplicationName(RuleApplication application) => application switch
    {
        RuleApplication.Automatic => "Automatikus átírás",
        RuleApplication.Conditional => "Feltételes átírás",
        RuleApplication.Alternative => "Külön mérhető alternatíva",
        RuleApplication.Experimental => "Felhasználói döntést igényel",
        RuleApplication.Diagnostic => "Diagnosztikai megfigyelés",
        RuleApplication.Composite => "Összevont javaslat",
        _ => application.ToString()
    };
}
