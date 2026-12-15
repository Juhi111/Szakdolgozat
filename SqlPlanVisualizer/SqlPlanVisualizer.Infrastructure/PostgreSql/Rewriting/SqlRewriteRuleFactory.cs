using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A közös katalógusban rögzített sorrendben hozza létre a tényleges átíró szabályokat.</summary>
public static class SqlRewriteRuleFactory
{
    public static IReadOnlyList<ISqlRewriteRule> CreateDefault(IEnumerable<DatabaseTableMetadata>? tables = null) =>
        RuleCatalog.EngineRewrites.Select(rule => Create(rule.RuleId, tables)).ToArray();

    private static ISqlRewriteRule Create(string id, IEnumerable<DatabaseTableMetadata>? tables) => id switch
    {
        "ARITHMETIC_EQUALITY_REWRITE" => new ArithmeticEqualityRewriteRule(),
        "COUNT_EXISTENCE_REWRITE" => new CountExistenceRewriteRule(),
        "LIKE_LITERAL_REWRITE" => new LikeLiteralRewriteRule(),
        "BOOLEAN_CASE_REWRITE" => new BooleanCaseRewriteRule(),
        "DATE_CAST_RANGE_REWRITE" => new DateCastRangeRewriteRule(),
        "YEAR_RANGE_REWRITE" => new YearRangeRewriteRule(),
        "DATE_TRUNC_RANGE_REWRITE" => new DateTruncRangeRewriteRule(),
        FormattedDateRangeRewriteRule.Id => new FormattedDateRangeRewriteRule(),
        "HAVING_GROUP_KEY_REWRITE" => new HavingGroupKeyRewriteRule(),
        "OR_TO_IN_REWRITE" => new OrToInRewriteRule(),
        "SINGLETON_IN_REWRITE" => new SingletonInRewriteRule(),
        "DUPLICATE_IN_REWRITE" => new DuplicateInRewriteRule(),
        "NOT_IN_EXISTS_REWRITE" => new NotInExistsRewriteRule(tables),
        "LEFT_JOIN_ANTI_REWRITE" => new LeftJoinAntiRewriteRule(tables),
        "REDUNDANT_DISTINCT_REWRITE" => new RedundantDistinctRewriteRule(tables),
        "DISTINCT_JOIN_EXISTS_REWRITE" => new DistinctJoinExistsRewriteRule(tables),
        DistinctRowNumberRewriteRule.Id => new DistinctRowNumberRewriteRule(tables),
        _ => throw new InvalidOperationException($"Nincs regisztrált átíró osztály: {id}")
    };
}
