# Tesztkód-áttekintés – 2026. december 15.

A kiinduló 177 C# tesztfájl leltára. A tesztmetódusok és adatvezérelt esetek, az ismétlődő tesztduplák, valamint az egymással átfedő parser-, szabály- és integrációs ellenőrzések összevetése alapján döntöttünk a tesztek megtartásáról vagy összevonásáról. A változatlan fájloknál nem találtunk olyan egyértelmű redundanciát, amelynek eltávolítása indokolt lett volna ebben a körben. Ez statikus áttekintés, nem utasítás- vagy áglefedettség-mérés.

| Mutató | Előtte | Utána |
| --- | ---: | ---: |
| C# fájl | 177 | 152 |
| Forrássor (üres sorokkal együtt) | 21686 | 20549 |
| Felfedezhető teszteset, az opcionálissal együtt | 1567 | 1519 |

## Megtartási elvek

- A SQL-szemantika, NULL, dátumhatárok, eltérő adattípusok, operátorok és sémák, érvénytelen bemenet, megszakítás, elavult azonosítók, biztonságos rutinmentés, valamint a tényleges PostgreSQL- és WPF-regressziók önálló értéket képviselnek.
- Azonos működés pozitív eseteit lehetőség szerint a valódi parseren és a szabályon végigfutó meglévő tesztbe helyeztük. A mesterséges, határértékes vagy hiányos állapotokat vizsgáló esetek megmaradtak, ahol a parser nem állítja elő azokat.
- A közös WPF-parancsvárakozás, kiosztás, név szerinti vezérlőkeresés, kontraszt és képernyőkép segédkód csak egy helyen szerepel.
- Az adatbázisos idézőjel- és backslash-kezelés két külön kódág, mindkettőt teszteljük.
- A darabszámot nem különböző esetek egy tesztbe rejtésével csökkentjük; a továbbra is szükséges adatvezérelt sorok megmaradnak.

## Fájlonkénti leltár

| Tesztfájl | Korábbi esetek | Jelenlegi esetek | Döntés |
| --- | ---: | ---: | --- |
| `WPF/DatabaseConnectionViewModelTests.cs` | 10 | 10 | Megtartva |
| `WPF/DiagnosticsViewModelTests.cs` | 5 | 5 | Megtartva |
| `WPF/EducationalRuleRegistrationTests.cs` | 2 | 2 | Megtartva |
| `WPF/ExperimentalRewriteViewTests.cs` | 3 | 3 | Egyszerűsítve / közösítve |
| `WPF/KnowledgeWindowTests.cs` | 2 | 2 | Megtartva |
| `WPF/OfflineAnalysisViewModelTests.cs` | 7 | 7 | Megtartva |
| `WPF/OperationProgressTests.cs` | 3 | 3 | Megtartva |
| `WPF/PlanChangeStoryViewTests.cs` | 1 | 1 | Megtartva |
| `WPF/PlanControlPresentationTests.cs` | 11 | 11 | Egyszerűsítve / közösítve |
| `WPF/PlanVisualizationViewTests.cs` | 1 | 1 | Megtartva |
| `WPF/PracticeViewTests.cs` | 6 | 6 | Egyszerűsítve / közösítve |
| `WPF/PreviewCardInteractionTests.cs` | 6 | 6 | Egyszerűsítve / közösítve |
| `WPF/PreviewIntegrationTests.EmptyResults.cs` | 1 | 1 | Egyszerűsítve / közösítve |
| `WPF/PreviewIntegrationTests.Experimental.cs` | 10 | 10 | Egyszerűsítve / közösítve |
| `WPF/PreviewIntegrationTests.InputLifecycle.cs` | 10 | 10 | Egyszerűsítve / közösítve |
| `WPF/PreviewIntegrationTests.MeasurementSamples.cs` | 8 | 8 | Egyszerűsítve / közösítve |
| `WPF/PreviewIntegrationTests.MetadataPreparation.cs` | 7 | 7 | Egyszerűsítve / közösítve |
| `WPF/PreviewIntegrationTests.Navigation.cs` | 5 | 5 | Megtartva |
| `WPF/PreviewIntegrationTests.OfflineRewrites.cs` | 4 | 4 | Egyszerűsítve / közösítve |
| `WPF/PreviewIntegrationTests.RoutineWorkflow.cs` | 12 | 12 | Egyszerűsítve / közösítve |
| `WPF/PreviewIntegrationTests.Workflow.cs` | 12 | 12 | Megtartva |
| `WPF/PreviewIntegrationTests.cs` | 13 | 13 | Egyszerűsítve / közösítve |
| `WPF/PreviewLayoutTests.cs` | 3 | 3 | Egyszerűsítve / közösítve |
| `WPF/QueryPlanJsonWindowTests.cs` | 1 | 1 | Egyszerűsítve / közösítve |
| `WPF/QueryPlansViewModelTests.Export.cs` | 9 | 9 | Megtartva |
| `WPF/QueryPlansViewModelTests.cs` | 3 | 3 | Megtartva |
| `WPF/QuickHistoryViewModelTests.cs` | 9 | 9 | Megtartva |
| `WPF/QuickOptimizationSuggestionExportTests.cs` | 8 | 8 | Egyszerűsítve / közösítve |
| `WPF/QuickOptimizationTests.cs` | 26 | 26 | Egyszerűsítve / közösítve |
| `WPF/RoutineBatchViewModelTests.BulkApply.cs` | 10 | 10 | Megtartva |
| `WPF/RoutineBatchViewModelTests.BulkSuggestions.cs` | 11 | 11 | Megtartva |
| `WPF/RoutineBatchViewModelTests.Discovery.cs` | 4 | 4 | Megtartva |
| `WPF/RoutineBatchViewModelTests.Suggestions.cs` | 21 | 21 | Megtartva |
| `WPF/RoutineBatchViewModelTests.Timing.cs` | 7 | 7 | Megtartva |
| `WPF/RoutineBatchViewModelTests.cs` | 29 | 29 | Megtartva |
| `WPF/RoutineBatchViewTests.cs` | 9 | 9 | Egyszerűsítve / közösítve |
| `WPF/RoutineBrowserViewModelTests.cs` | 11 | 11 | Megtartva |
| `WPF/RoutineDefinitionViewTests.cs` | 2 | 2 | Megtartva |
| `WPF/SqlKnowledgeViewModelTests.cs` | 6 | 6 | Megtartva |
| `WPF/SqlKnowledgeViewTests.cs` | 3 | 3 | Egyszerűsítve / közösítve |
| `WPF/WpfTestExecution.cs` | 0 | 0 | Megtartva |
| `WPF/WpfTestHelpers.cs` | 0 | 0 | Egyszerűsítve / közösítve |
| `Core/AnalysisOverviewTests.cs` | 7 | 7 | Megtartva |
| `Core/AnalysisRuleTest/ArithmeticOnColumnRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/CaseInPredicateRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/CastOnColumnRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/ConcatenationInPredicateRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/CountForExistenceRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/DistinctRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/AnalysisRuleTest/FunctionOnColumnRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/LargeOffsetRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/LeadingWildcardSearchRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/LikeWithoutWildcardRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/LimitWithoutOrderRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/AnalysisRuleTest/NaturalJoinUsageRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/NotInSubqueryRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/NotInWithNullLiteralRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/OptionalParameterFilterRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/PossibleCartesianProductRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/RandomOrderingRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/RowFilterInHavingRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/SelectStarRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/SqlAnalysisServiceTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/UnionDeduplicationRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisRuleTest/YearExtractionInPredicateRuleTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/AnalysisWorkflowServiceTests.cs` | 4 | 4 | Megtartva |
| `Core/AutomaticMetadataTests.cs` | 6 | 6 | Egyszerűsítve / közösítve |
| `Core/BriefTimingAssessmentTests.cs` | 14 | 14 | Megtartva |
| `Core/BroaderRewriteLiveTests.cs` | 1 | 1 | Megtartva |
| `Core/BroaderRewriteTests.cs` | 56 | 55 | Egyszerűsítve / közösítve |
| `Core/CombinedAnalysisServiceTests.cs` | 1 | 1 | Megtartva |
| `Core/CombinedRuleTests/CombinedTestData.cs` | 0 | 0 | Megtartva |
| `Core/CombinedRuleTests/FunctionFilterWithHighRemovalRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/CombinedRuleTests/OrderByWithSortSpillRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/CombinedRuleTests/OrderedLimitWithLargeSortRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/CombinedRuleTests/PredicateCorrelationTests.cs` | 14 | 14 | Megtartva |
| `Core/CombinedRuleTests/StructuralCorrelationTests.cs` | 7 | 7 | Megtartva |
| `Core/CombinedSqlRewriteTests.cs` | 11 | 11 | Megtartva |
| `Core/ComplexSqlRewriteLiveTests.cs` | 1 | 1 | Megtartva |
| `Core/ComplexSqlRewriteTests.cs` | 30 | 29 | Egyszerűsítve / közösítve |
| `Core/DatabaseConnectionSecurityTests.cs` | 11 | 11 | Megtartva |
| `Core/DatabaseReviewTests.cs` | 1 | 1 | Megtartva |
| `Core/DatabaseServiceBoundaryTests.cs` | 9 | 8 | Egyszerűsítve / közösítve |
| `Core/DateTruncRewriteTests.cs` | 27 | 23 | Egyszerűsítve / közösítve |
| `Core/DiagnosticLogTests.cs` | 3 | 3 | Megtartva |
| `Core/DistinctRowNumberRewriteTests.cs` | 17 | 16 | Egyszerűsítve / közösítve |
| `Core/EducationalRuleExpansionTests.cs` | 53 | 53 | Megtartva |
| `Core/EducationalRulesLiveTests.cs` | 1 | 1 | Megtartva |
| `Core/EvidenceRuleTests.cs` | 25 | 25 | Megtartva |
| `Core/EvidenceRulesLiveTests.cs` | 1 | 1 | Megtartva |
| `Core/ExpandedSqlRewriteTests.cs` | 51 | 48 | Egyszerűsítve / közösítve |
| `Core/ExperimentalRewriteTests.cs` | 26 | 26 | Megtartva |
| `Core/ExplainQueryValidatorTests.cs` | 10 | 9 | Egyszerűsítve / közösítve |
| `Core/FileSystemTests/AnalysisHistoryServiceTests.cs` | 5 | 5 | Megtartva |
| `Core/FileSystemTests/AtomicFileWriterTests.cs` | 9 | 9 | Megtartva |
| `Core/FileSystemTests/DatabaseConnectionProfileServiceTests.cs` | 6 | 6 | Megtartva |
| `Core/FileSystemTests/HistorySnapshotTests.cs` | 20 | 20 | Megtartva |
| `Core/FileSystemTests/PdfComparisonTests.cs` | 5 | 5 | Megtartva |
| `Core/FileSystemTests/PdfServiceTests.cs` | 1 | 1 | Megtartva |
| `Core/FileSystemTests/UserSettingsServiceTests.cs` | 1 | 1 | Megtartva |
| `Core/ForeignKeyIndexTests.cs` | 8 | 8 | Megtartva |
| `Core/FormattedDateRewriteTests.cs` | 39 | 39 | Megtartva |
| `Core/IndexAssessmentSnapshotTests.cs` | 6 | 6 | Megtartva |
| `Core/IndexMetadataTests.cs` | 20 | 20 | Megtartva |
| `Core/KnowledgeCatalogTests.cs` | 10 | 10 | Megtartva |
| `Core/LegacyDateRangeRewriteTests.cs` | 23 | 23 | Megtartva |
| `Core/LegacyYearRangeRewriteTests.cs` | 18 | 18 | Megtartva |
| `Core/ManualRewritePackTests.cs` | 2 | 2 | Megtartva |
| `Core/MetadataContextTests.cs` | 10 | 10 | Megtartva |
| `Core/MetadataRewritePreparationTests.cs` | 6 | 6 | Megtartva |
| `Core/ParameterizedDateRewriteTests.cs` | 38 | 37 | Egyszerűsítve / közösítve |
| `Core/ParserTests/AstArgumentValidationTests.cs` | 4 | 4 | Megtartva |
| `Core/ParserTests/AstContextResolverTests.cs` | 4 | 4 | Megtartva |
| `Core/ParserTests/AstPathFormatterTests.cs` | 2 | 2 | Megtartva |
| `Core/ParserTests/CartesianConnectionTests.cs` | 32 | 32 | Megtartva |
| `Core/ParserTests/PlanAdditionalPropertiesTests.cs` | 1 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/ParserTests/PostgreSqlAstWalkerTests.cs` | 1 | 1 | Megtartva |
| `Core/ParserTests/PostgreSqlPlanParserTests.cs` | 2 | 1 | Egyszerűsítve / közösítve |
| `Core/ParserTests/PostgreSqlQueryParserTests.cs` | 2 | 1 | Egyszerűsítve / közösítve |
| `Core/ParserTests/PostgreSqlQueryPathTests.cs` | 8 | 9 | Egyszerűsítve / közösítve |
| `Core/ParserTests/PostgreSqlQueryServiceTests.cs` | 24 | 24 | Egyszerűsítve / közösítve |
| `Core/ParserTests/PostgreSqlUnicodeTests.cs` | 19 | 19 | Megtartva |
| `Core/ParserTests/WildcardProjectionCollectorTests.cs` | 3 | – | Ellenőrzés átkerült a parser/szabályfolyamat tesztjébe |
| `Core/PlanChangeCardTests.cs` | 3 | 3 | Megtartva |
| `Core/PlanChangeStoryTests.cs` | 6 | 6 | Megtartva |
| `Core/PlanGraphTests.cs` | 4 | 4 | Megtartva |
| `Core/PlanOperatorGuideTests.cs` | 9 | 9 | Megtartva |
| `Core/PlanOriginTests.cs` | 4 | 4 | Megtartva |
| `Core/PlanRuleTests/HashAggregateSpillRuleTests.cs` | 1 | – | Beolvasztva a tervtárolási tesztekbe |
| `Core/PlanRuleTests/HashBatchRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/PlanRuleTests/HighFilterRemovalRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/PlanRuleTests/HighHeapFetchesRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/PlanRuleTests/IntermediateStorageSpillRuleTests.cs` | 1 | – | Beolvasztva a tervtárolási tesztekbe |
| `Core/PlanRuleTests/LargeSortForLimitRuleTests.cs` | 4 | 4 | Megtartva |
| `Core/PlanRuleTests/LossyBitmapHeapScanRuleTests.cs` | 1 | – | Beolvasztva a tervtárolási tesztekbe |
| `Core/PlanRuleTests/ParallelWorkerShortageRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/PlanRuleTests/PlanAnalysisServiceTests.cs` | 1 | 1 | Megtartva |
| `Core/PlanRuleTests/RepeatedSequentialScanRuleTests.cs` | 1 | 1 | Megtartva |
| `Core/PlanRuleTests/RowEstimateMismatchRuleTests.cs` | 4 | 4 | Megtartva |
| `Core/PlanRuleTests/SortSpillRuleTests.cs` | 1 | – | Beolvasztva a tervtárolási tesztekbe |
| `Core/PlpgsqlExtractionTests.cs` | 19 | 19 | Megtartva |
| `Core/PostgreSqlPlanServiceTests.cs` | 1 | 1 | Egyszerűsítve / közösítve |
| `Core/PracticeTests.cs` | 7 | 7 | Megtartva |
| `Core/PredicateRewriteIsolationTests.cs` | 2 | 2 | Megtartva |
| `Core/QuickOptimizationRewriteMeasurementTests.cs` | 13 | 13 | Megtartva |
| `Core/RecordingExplainService.cs` | 0 | 0 | Megtartva |
| `Core/RelationalRewriteLiveTests.cs` | 1 | 1 | Megtartva |
| `Core/RelationalRewriteTests.cs` | 51 | 51 | Megtartva |
| `Core/RelationalTableResolutionTests.Live.cs` | 1 | 1 | Megtartva |
| `Core/RelationalTableResolutionTests.cs` | 13 | 13 | Megtartva |
| `Core/ReportWordingTests.cs` | 2 | 2 | Megtartva |
| `Core/RewriteExecutionTests.cs` | 12 | 12 | Megtartva |
| `Core/RewriteMeasurementLimitsTests.cs` | 4 | 4 | Megtartva |
| `Core/RewriteMetadataTests.cs` | 18 | 18 | Megtartva |
| `Core/RewritePresentationTests.cs` | 7 | 7 | Megtartva |
| `Core/RewriteStepMeasurementTests.cs` | 5 | 5 | Megtartva |
| `Core/RoutineBatchAnalysisTests.cs` | 6 | 6 | Megtartva |
| `Core/RoutineCatalogRewriteDemoTests.cs` | 5 | 5 | Megtartva |
| `Core/RoutineCatalogTests.cs` | 3 | 3 | Megtartva |
| `Core/RoutineCatalogUpdateTests.cs` | 2 | 2 | Megtartva |
| `Core/RoutineDefinitionFormattingTests.cs` | 10 | 10 | Megtartva |
| `Core/RoutineDefinitionHighlightTests.cs` | 16 | 16 | Megtartva |
| `Core/RoutineEmptyResultTests.cs` | 21 | 21 | Megtartva |
| `Core/RoutineOptimizationPipelineTests.cs` | 28 | 28 | Megtartva |
| `Core/RoutineParameterSuggestionTests.cs` | 30 | 30 | Egyszerűsítve / közösítve |
| `Core/RoutineRewritePlanTests.cs` | 9 | 9 | Megtartva |
| `Core/RoutineSelectSafetyTests.cs` | 36 | 36 | Megtartva |
| `Core/RoutineSqlPreparationTests.cs` | 15 | 15 | Megtartva |
| `Core/RuleClassificationTests.cs` | 3 | 3 | Megtartva |
| `Core/RuleEvaluationTests.cs` | 1 | 1 | Megtartva |
| `Core/SqlFindingMetadataTests.cs` | 13 | 13 | Megtartva |
| `Core/SqlKnowledgeCatalogTests.cs` | 18 | 14 | Egyszerűsítve / közösítve |
| `Core/SqlRewriteComparisonTests.cs` | 20 | 20 | Megtartva |
| `Core/SqlRewriteExplanationTests.cs` | 10 | 10 | Egyszerűsítve / közösítve |
| `Core/SqlRewriteTests.cs` | 21 | 21 | Megtartva |
| `Core/UntypedDateRewriteTests.cs` | 47 | 41 | Egyszerűsítve / közösítve |
| `Core/VisualizationRepairTests.cs` | 1 | 1 | Megtartva |
| `Core/PlanRuleTests/PlanStorageRuleTests.cs` | – | 4 | Új közös tesztosztály |
