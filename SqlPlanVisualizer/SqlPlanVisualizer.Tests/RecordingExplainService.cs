using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Tests;

internal sealed class RecordingExplainService(string json = "[{\"Plan\":{\"Node Type\":\"Seq Scan\"}}]") : IDatabaseExplainService
{
    public int Calls { get; private set; }
    public bool Actual { get; private set; }
    public string? Sql { get; private set; }
    public string Json { get; set; } = json;
    private Task<string> Run(string sql, bool actual, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Calls++;
        Sql = sql;
        Actual = actual;
        return Task.FromResult(Json);
    }
    public Task<string> GetActualPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) => Run(sql, true, cancellationToken);
    public Task<string> GetEstimatedPlanAsync(DatabaseConnectionOptions options, string password, string sql, CancellationToken cancellationToken = default) => Run(sql, false, cancellationToken);
}
