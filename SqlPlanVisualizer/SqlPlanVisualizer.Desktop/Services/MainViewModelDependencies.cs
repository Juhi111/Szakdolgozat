using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Desktop.Configuration;
using SqlPlanVisualizer.Infrastructure.FileSystem;
using SqlPlanVisualizer.Infrastructure.PostgreSql;

namespace SqlPlanVisualizer.Desktop.Services;

public interface IInputFileDialogService
{
    string? SelectSqlFile();
    string? SelectJsonFile();
}

public interface IAnalysisSummaryWindowService
{
    bool ConfirmFilePair(int statementIndex, int planIndex) => false;
    void Show(CombinedAnalysisResult result, string? analyzedSql = null, DatabaseSession? session = null,
        SqlRewriteComparisonService? comparisonService = null, SqlAnalysisService? sqlAnalysis = null);
}

/// <summary>A főablak függőségeinek összeállítása egy helyen; tesztben helyettesíthetők.</summary>
public sealed record MainViewModelDependencies(IAnalysisWorkflowService Workflow, IAnalysisHistoryRecorder History,
    ITextFileReader TextReader, IInputFileDialogService FileDialogs, IAnalysisSummaryWindowService SummaryWindows,
    SqlAnalysisService SqlAnalysis, Func<IDatabaseExplainService, CombinedAnalysisResult, SqlRewriteComparisonService> CreateComparison)
{
    public static MainViewModelDependencies Create(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var sql = AnalysisServiceFactory.CreateSqlAnalysisService(settings);
        var plans = AnalysisServiceFactory.CreatePlanAnalysisService(settings);
        var workflow = new AnalysisWorkflowService(sql, plans, AnalysisServiceFactory.CreateCombinedAnalysisService(), new PostgreSqlIndexMetadataService());
        return new(workflow, new AnalysisHistoryRecorder(new UserSettingsService(), new AnalysisHistoryService(), new AnalysisHistoryMapper()),
            new TextFileReader(), new FileDialogService(), new AnalysisSummaryWindowService(), sql,
            (explain, result) => new SqlRewriteComparisonService(explain, sql, plans, workflow.CreateMetadataReader(result), executionService: new PostgreSqlRewriteExecutionService()));
    }
}
