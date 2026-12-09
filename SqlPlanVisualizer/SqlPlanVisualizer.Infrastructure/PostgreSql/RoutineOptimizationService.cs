using System.Runtime.CompilerServices;
using Npgsql;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az egyedi és a tömeges nézet egyetlen teljes-rutin folyamata.</summary>
public sealed class RoutineOptimizationService : IRoutineOptimizationService
{
    private readonly RoutineOptimizationPlanner _planner;
    private readonly IRoutineCatalogService _catalog;
    private readonly IRoutineTestService _tests;
    private readonly IRoutineUpdateService _updates;
    private readonly SqlRewriteComparisonService _metadata;
    private readonly ConditionalWeakTable<RoutineTestReport, VerifiedRun> _verified = new();
    private sealed record VerifiedRun(string Original, string Replacement, string SourceIdentity, string RequestFingerprint);

    public RoutineOptimizationService(RoutineOptimizationPlanner? planner = null, IRoutineCatalogService? catalog = null,
        IRoutineTestService? tests = null, IRoutineUpdateService? updates = null, SqlRewriteComparisonService? metadata = null)
    {
        _planner = planner ?? new();
        _catalog = catalog ?? new PostgreSqlRoutineCatalogService();
        _tests = tests ?? new PostgreSqlRoutineTestService();
        _updates = updates ?? new PostgreSqlRoutineUpdateService();
        _metadata = metadata ?? new(new PostgreSqlExplainService(), new SqlAnalysisService([]), new PlanAnalysisService([]),
            new PostgreSqlMetadataService(), new PostgreSqlIndexMetadataService());
    }

    public RoutineOptimizationPlan Prepare(RoutineSource source) => _planner.Prepare(source);

    public async Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
        DatabaseConnectionOptions sourceOptions, string sourcePassword, DatabaseConnectionOptions testOptions, string testPassword,
        IProgress<string>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var source = sourceOptions.Copy(); var target = testOptions.Copy();
        // A külön tesztadatbázisban ugyanazokat a sémaneveket oldjuk fel, mint a forráskapcsolaton.
        target.Schema = source.Schema;
        plan = ValidatePlan(plan);
        if (!plan.CanTest) throw new InvalidOperationException(plan.TestBlockReason);
        if (cases.Count is < 1 or > 20) throw new ArgumentException("Adj meg 1–20 tesztesetet.", nameof(cases));
        if (measurementPairs is not (3 or 5)) throw new ArgumentException("3 vagy 5 mérési pár választható.", nameof(measurementPairs));
        var inputs = cases.Select(test => new RoutineTestCase(test.Name, test.Arguments.ToArray())).ToArray();
        progress?.Report("A forrás és a külön tesztadatbázis ellenőrzése…");
        await EnsureSeparateDatabasesAsync(source, sourcePassword, target, testPassword, token);
        await EnsureCurrentDefinitionAsync(plan, source, sourcePassword, token);
        await CheckRewriteConditionsAsync(plan, source, sourcePassword, token);
        await CheckRewriteConditionsAsync(plan, target, testPassword, token);
        var request = new RoutineTestRequest(plan.Source.Routine, plan.Source.Definition, plan.ReplacementDefinition, inputs, measurementPairs);
        var report = await _tests.TestAsync(target, testPassword, request, progress, token);
        token.ThrowIfCancellationRequested();
        if (report.RequestFingerprint != request.Fingerprint)
            throw new InvalidOperationException("A teszteredmény nem ehhez a rutinmódosításhoz tartozik.");
        if (report.CanApply)
        {
            await EnsureCurrentDefinitionAsync(plan, source, sourcePassword, token);
            _verified.Add(report, new(plan.Source.Definition, plan.ReplacementDefinition, Identity(source), request.Fingerprint));
        }
        return report;
    }

    public async Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions,
        string sourcePassword, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var source = sourceOptions.Copy();
        plan = ValidatePlan(plan);
        if (!report.CanApply || !_verified.TryGetValue(report, out var verified) || verified.Original != plan.Source.Definition ||
            verified.Replacement != plan.ReplacementDefinition || verified.SourceIdentity != Identity(source) || verified.RequestFingerprint != report.RequestFingerprint)
            throw new InvalidOperationException("A mentéshez előbb ezen a kapcsolaton előkészített rutin teljes tesztjének kell sikerülnie.");
        await EnsureCurrentDefinitionAsync(plan, source, sourcePassword, token);
        await CheckRewriteConditionsAsync(plan, source, sourcePassword, token);
        // Egy jóváhagyott eredményből egy mentési kísérlet indulhat. Bizonytalan COMMIT után nincs vak ismétlés.
        _verified.Remove(report);
        await _updates.ApplyAsync(source, sourcePassword, plan.Update, token);
    }

    private RoutineOptimizationPlan ValidatePlan(RoutineOptimizationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var expected = _planner.Prepare(plan.Source);
        if (!expected.HasChanges || expected.ReplacementDefinition != plan.ReplacementDefinition ||
            !expected.Changes.Select(ChangeIdentity).SequenceEqual(plan.Changes.Select(ChangeIdentity)))
            throw new InvalidOperationException("A módosítás terve megváltozott. Készíts új rutinelemzést.");
        return expected;
    }
    private static string ChangeIdentity(RoutineSqlChange change) => $"{change.Number}\0{change.Suggestion.RuleId}\0{change.Suggestion.OriginalSql}\0{change.Suggestion.SuggestedSql}";

    private async Task EnsureCurrentDefinitionAsync(RoutineOptimizationPlan plan, DatabaseConnectionOptions options, string password, CancellationToken token)
    {
        string? current = await _catalog.GetDefinitionAsync(options, password, plan.Source.Routine, token);
        if (current != plan.Source.Definition)
            throw new InvalidOperationException("A rutin az elemzés óta megváltozott vagy megszűnt. Töltsd be újra.");
    }
    private async Task CheckRewriteConditionsAsync(RoutineOptimizationPlan plan, DatabaseConnectionOptions options, string password, CancellationToken token)
    {
        // Always regenerate metadata requirements from the source instead of trusting a displayed/deserialized plan.
        var current = _planner.Prepare(plan.Source);
        foreach (var change in current.Changes)
        {
            token.ThrowIfCancellationRequested();
            var steps = change.Suggestion.AppliedSteps.Count > 0 ? change.Suggestion.AppliedSteps : new[] { change.Suggestion };
            foreach (var step in steps)
            {
                var check = await _metadata.CheckSuggestionMetadataAsync(step, options, password, token);
                if (check.BlocksExecution || step.MetadataRequirement is not null && check.Status != MetadataCheckStatus.Passed)
                    throw new InvalidOperationException($"SQL {change.Number}: {check.Message}");
            }
        }
    }
    private static string Identity(DatabaseConnectionOptions options) => $"{options.Host.ToLowerInvariant()}:{options.Port}/{options.Database}/{options.Username}/{options.Schema}/{options.TlsMode}";

    internal static async Task EnsureSeparateDatabasesAsync(DatabaseConnectionOptions source, string sourcePassword,
        DatabaseConnectionOptions target, string targetPassword, CancellationToken token)
    {
        static bool SameEndpoint(DatabaseConnectionOptions a, DatabaseConnectionOptions b) =>
            a.Host.Equals(b.Host, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port && a.Database == b.Database;
        if (SameEndpoint(source, target)) throw new InvalidOperationException("A teljes rutin tesztjéhez a forrástól különálló tesztadatbázist válassz.");
        async Task<string> ServerIdentity(DatabaseConnectionOptions options, string password)
        {
            await using var connection = new NpgsqlConnection(PostgreSqlConnectionStringFactory.Create(options, password));
            await connection.OpenAsync(token);
            await using var command = new NpgsqlCommand("SELECT coalesce(pg_catalog.inet_server_addr()::text, 'socket') || ':' || coalesce(pg_catalog.inet_server_port()::text, '') || '/' || pg_catalog.current_database()", connection);
            return (string)(await command.ExecuteScalarAsync(token))!;
        }
        string sourceId = await ServerIdentity(source, sourcePassword);
        string targetId = await ServerIdentity(target, targetPassword);
        if (sourceId == targetId) throw new InvalidOperationException("A két kapcsolat ugyanahhoz az adatbázishoz vezet. Válassz külön tesztadatbázist.");
    }
}
