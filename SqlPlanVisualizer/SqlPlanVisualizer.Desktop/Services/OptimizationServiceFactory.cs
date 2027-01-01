using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Desktop.ViewModels;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

namespace SqlPlanVisualizer.Desktop.Services;

/// <summary>Az optimalizálási munkamenet szolgáltatásait egy helyen állítja össze.</summary>
internal static class OptimizationServiceFactory
{
    /// <summary>Összeköti az elemzést, átírást, metaadat-előkészítést és mérést a fő nézetmodell számára.</summary>
    public static QuickOptimizationViewModel Create(AppSettings settings, DatabaseSession session)
    {
        var analysis = AnalysisServiceFactory.Create(settings);
        var rewriteService = new SqlRewriteService(SqlRewriteRuleFactory.CreateDefault());
        var explain = new PostgreSqlExplainService();
        var comparison = new SqlRewriteComparisonService(explain, analysis.Sql, analysis.Plans,
            new PostgreSqlMetadataService(), new PostgreSqlIndexMetadataService(), new PostgreSqlRewriteExecutionService());
        var measurement = new QuickOptimizationMeasurementService(analysis.Workflow, explain, comparison);
        var preparation = new MetadataRewritePreparationService(new PostgreSqlIndexMetadataService());
        var routines = new RoutineOptimizationService(preparation: preparation);
        return new QuickOptimizationViewModel(new FileDialogService(), new TextFileReader(), session, analysis.Workflow, rewriteService, measurement,
            routineOptimization: routines, sqlPreparation: preparation);
    }
}
