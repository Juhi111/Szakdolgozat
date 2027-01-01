using SqlPlanVisualizer.Core.Models.Occurrences;

namespace SqlPlanVisualizer.Core.Models
{
    /// <summary>
    /// Egy SQL-utasítás sorszámát, típusát és az AST bejárásakor
    /// a collectorok által összegyűjtött előfordulásokat tárolja.
    /// Az elemzési szabályok ezek alapján állítják elő a javaslatokat.
    /// </summary>
    public class SqlStatementSummary
    {
        public List<SemanticObservation> SemanticObservations { get; } = new();
        public List<PredicateSimplificationOccurrence> PredicateSimplifications { get; } = new();
        public List<DateTruncOccurrence> DateTruncOccurrences { get; } = new();
        public List<CorrelatedScalarOccurrence> CorrelatedScalarOccurrences { get; } = new();
        public string StatementType { get; set; } = string.Empty;
        public List<WildcardProjectionOccurrence> WildcardProjections { get; set; } = new();
        public List<DistinctOccurrence> DistinctOccurrences { get; } = new();
        public List<NullComparisonOccurrence> NullComparisons { get; } = new();
        public List<LimitOccurrence> LimitOccurrences { get; } = new();
        public List<LikeOccurrence> LikeOccurrences { get; } = new();
        public List<FunctionOnColumnOccurrence> FunctionOnColumnOccurrences { get; } = new();
        public List<CastOnColumnOccurrence> CastOnColumnOccurrences { get; } = new();
        public List<ArithmeticOnColumnOccurrence> ArithmeticOnColumnOccurrences { get; } = new();
        public List<NotInSubqueryOccurrence> NotInSubqueryOccurrences { get; } = new();
        public List<YearExtractionOccurrence> YearExtractionOccurrences { get; } = new();
        public List<ConcatenationOccurrence> ConcatenationOccurrences { get; } = new();
        public List<OptionalParameterFilterOccurrence> OptionalParameterFilters { get; } = new();
        public List<CaseInPredicateOccurrence> CaseInPredicateOccurrences { get; } = new();
        public List<NotInWithNullLiteralOccurrence> NotInWithNullLiterals { get; } = new();
        public List<CountForExistenceOccurrence> CountForExistenceOccurrences { get; } = new();
        public List<RowFilterInHavingOccurrence> RowFiltersInHaving { get; } = new();
        public List<PossibleCartesianProductOccurrence> PossibleCartesianProducts { get; } = new();
        public List<OffsetOccurrence> OffsetOccurrences { get; } = new();
        public List<UnionDeduplicationOccurrence> UnionDeduplications { get; } = new();
        public List<NaturalJoinOccurrence> NaturalJoins { get; } = new();
        public List<RandomOrderingOccurrence> RandomOrderings { get; } = new();
        // A teljes utasítás szakasza már .NET-karakterindexben van, nem a parser UTF-8 bájtpozíciójában.
        public int? TextStart { get; set; }
        public int TextLength { get; set; }
        // Csak a külső lekérdezési blokk; a kombinált szabályok így nem keverik bele az allekérdezéseket.
        public SqlQueryBlockSummary? TopLevelQuery { get; set; }
        public int StatementIndex { get; set; }
    }
}
