using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Core.Models;

/// <summary>A megszakadt mérés hibája a már elkészült eredményellenőrzéssel együtt.</summary>
public sealed class RewriteExecutionException(DatabaseOperationException error, QueryResultCheck? resultCheck)
    : DatabaseOperationException(error.Message, error.SqlState, error.TimedOut, error.InnerException ?? error)
{
    public QueryResultCheck? ResultCheck { get; } = resultCheck;
}
