using SqlPlanVisualizer.Core.Models.Database;
namespace SqlPlanVisualizer.Core.Interfaces;
public interface IDatabaseReviewService
{
    Task<IndexAssessmentSnapshot> ReviewAsync(DatabaseConnectionOptions options, string password, string schema, CancellationToken cancellationToken = default);
}
