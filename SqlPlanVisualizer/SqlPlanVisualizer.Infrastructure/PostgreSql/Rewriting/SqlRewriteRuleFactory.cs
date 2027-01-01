using PgSqlParser;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A közös katalógusban rögzített sorrendben hozza létre a tényleges átíró szabályokat.</summary>
public static class SqlRewriteRuleFactory
{
    public static IReadOnlyList<ISqlRewriteRule> CreateDefault(IEnumerable<DatabaseTableMetadata>? tables = null) =>
        CreateDefault(tables, RewriteAst.Parse);

    /// <summary>A szabálykészlet egy közös, csak olvasott parse-eredményt használ az egymás utáni próbákhoz.</summary>
    internal static IReadOnlyList<ISqlRewriteRule> CreateDefault(IEnumerable<DatabaseTableMetadata>? tables, Func<string, ParseResult> parse)
    {
        // Csak az utolsó SQL fáját tartjuk meg; minden módosító szabály saját másolaton dolgozik.
        var gate = new object();
        string? lastSql = null;
        ParseResult? lastParsed = null;
        ParseResult ReadInput(string sql)
        {
            lock (gate)
            {
                if (lastParsed is null || lastSql != sql)
                {
                    lastParsed = parse(sql);
                    lastSql = sql;
                }
                return lastParsed;
            }
        }

        return RuleCatalog.EngineRewrites.Select(entry =>
        {
            var rule = Create(entry.RuleId, tables);
            rule.ReadInput = ReadInput;
            return rule;
        }).ToArray();
    }

    /// <summary>A katalógus szabályazonosítóját a tényleges átíró osztályra képezi; hiányzó bekötést hibával jelez.</summary>
    internal static PostgreSqlRewriteRule Create(string id, IEnumerable<DatabaseTableMetadata>? tables = null) => id switch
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
        AggregateFilterRewriteRule.Id => new AggregateFilterRewriteRule(),
        RedundantGroupByRewriteRule.Id => new RedundantGroupByRewriteRule(tables),
        InnerOrderByRewriteRule.Id => new InnerOrderByRewriteRule(),
        UnionAllRewriteRule.Id => new UnionAllRewriteRule(tables),
        CteInliningRewriteRule.Id => new CteInliningRewriteRule(),
        PreAggregateJoinRewriteRule.Id => new PreAggregateJoinRewriteRule(tables),
        ScalarAggregateJoinRewriteRule.Id => new ScalarAggregateJoinRewriteRule(tables),
        CoalesceFilterRewriteRule.Id => new CoalesceFilterRewriteRule(tables),
        GroupedDistinctRewriteRule.Id => new GroupedDistinctRewriteRule(),
        ExistsSimplificationRewriteRule.Id => new ExistsSimplificationRewriteRule(),
        MergeInRewriteRule.Id => new MergeInRewriteRule(tables),
        LeftJoinInnerRewriteRule.Id => new LeftJoinInnerRewriteRule(tables),
        AndToNotInRewriteRule.Id => new AndToNotInRewriteRule(),
        DuplicateOrderByRewriteRule.Id => new DuplicateOrderByRewriteRule(),
        CountConstantRewriteRule.Id => new CountConstantRewriteRule(),
        _ => throw new InvalidOperationException($"Nincs regisztrált átíró osztály: {id}")
    };
}
