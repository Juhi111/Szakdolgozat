using System.Diagnostics;
using PgSqlParser;
using System.Runtime.CompilerServices;
using SqlPlanVisualizer.Core.Analysis;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Core.Models.Database;
using SqlPlanVisualizer.Infrastructure.Diagnostics;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Az egyedi és a tömeges nézet közös SELECT-előkészítési, mérési és mentési folyamata.</summary>
public sealed class RoutineOptimizationService : IRoutineOptimizationService
{
    private readonly RoutineOptimizationPlanner _planner;
    private readonly IRoutineCatalogService _catalog;
    private readonly IRewriteExecutionService? _execution;
    private readonly IRoutineUpdateService _updates;
    private readonly SqlRewriteComparisonService _metadata;
    private readonly MetadataRewritePreparationService? _preparation;
    private readonly ConditionalWeakTable<RoutineTestReport, VerifiedRun> _verified = new();
    private sealed record VerifiedRun(string Original, string Replacement, string SourceIdentity, string RequestFingerprint);

    public RoutineOptimizationService(RoutineOptimizationPlanner? planner = null, IRoutineCatalogService? catalog = null,
        IRewriteExecutionService? execution = null, IRoutineUpdateService? updates = null, SqlRewriteComparisonService? metadata = null,
        MetadataRewritePreparationService? preparation = null)
    {
        _planner = planner ?? new();
        _catalog = catalog ?? new PostgreSqlRoutineCatalogService();
        _execution = execution;
        _updates = updates ?? new PostgreSqlRoutineUpdateService();
        _preparation = preparation;
        _metadata = metadata ?? new(new PostgreSqlExplainService(), new SqlAnalysisService([]), new PlanAnalysisService([]),
            new PostgreSqlMetadataService(), new PostgreSqlIndexMetadataService());
    }

    public RoutineOptimizationPlan Prepare(RoutineSource source) => _planner.Prepare(source);
    /// <summary>A rutinból kiemelt SELECT-ekhez az elérhető katalógusadatokkal készít átírási tervet.</summary>
    public Task<RoutineOptimizationPlan> PrepareAsync(RoutineSource source, DatabaseConnectionOptions options, string password,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return _preparation is null ? Task.FromResult(_planner.Prepare(source, token))
            : _preparation.PrepareRoutineAsync(source, _planner, options, password, token);
    }

    /// <summary>Friss rutinon gyűjt tesztértékeket, majd újból ellenőrzi, hogy közben nem változott-e a definíció.</summary>
    public async Task<RoutineTestValueSuggestions> SuggestTestCasesAsync(RoutineOptimizationPlan plan, IReadOnlyList<string> currentArguments,
        DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default, bool preserveExisting = false)
    {
        token.ThrowIfCancellationRequested();
        var source = sourceOptions.Copy();
        plan = await ValidatePlanAsync(plan, source, sourcePassword, token);
        var arguments = currentArguments.ToArray();
        await EnsureCurrentDefinitionAsync(plan, source, sourcePassword, token);
        var suggestions = await new RoutineParameterSuggestionService().SuggestAsync(plan, arguments, source, sourcePassword, progress, token, preserveExisting);
        await EnsureCurrentDefinitionAsync(plan, source, sourcePassword, token);
        return suggestions;
    }

    /// <summary>Előbb minden tesztértéket ellenőriz, majd esetenként és SELECT-enként mér; a menthető jelentést a konkrét tervhez köti.</summary>
    public async Task<RoutineTestReport> TestAsync(RoutineOptimizationPlan plan, IReadOnlyList<RoutineTestCase> cases, int measurementPairs,
        DatabaseConnectionOptions sourceOptions, string sourcePassword, IProgress<string>? progress = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (measurementPairs != RewriteMeasurementPolicy.DefaultPairs) throw new ArgumentException($"A rutin SELECT-jeit {RewriteMeasurementPolicy.DefaultPairs} mérési párral ellenőrizzük.", nameof(measurementPairs));
        var source = sourceOptions.Copy();
        plan = await ValidatePlanAsync(plan, source, sourcePassword, token);
        if (!plan.CanTest) throw new InvalidOperationException(plan.TestBlockReason);
        if (cases.Count is < 1 or > RoutineTestRequest.MaximumCases) throw new ArgumentException($"Adj meg 1–{RoutineTestRequest.MaximumCases} tesztesetet.", nameof(cases));
        var inputs = cases.Select(test => new RoutineTestCase(test.Name, test.Arguments.ToArray())).ToArray();
        // Minden beírt értéket ellenőrzünk a kapcsolat megnyitása előtt. A tesztértékek nem kerülnek a tárolt definícióba.
        var values = inputs.Select(test => RoutineSelectPreparation.ReadValues(plan.Parameters, test.Arguments)).ToArray();
        var request = new RoutineTestRequest(plan.Source.Routine, plan.Source.Definition, plan.ReplacementDefinition, inputs, measurementPairs);
        progress?.Report("A rutin aktuális definíciójának ellenőrzése…");
        await EnsureCurrentDefinitionAsync(plan, source, sourcePassword, token);
        var rows = new List<RoutineCaseTestReport>();
        for (int caseIndex = 0; caseIndex < inputs.Length; caseIndex++)
            foreach (var change in plan.Changes)
                rows.Add(await MeasureSelectAsync(change, inputs[caseIndex], values[caseIndex], caseIndex + 1, source, sourcePassword, progress, token));
        token.ThrowIfCancellationRequested();
        var report = new RoutineTestReport(request.Fingerprint, rows.AsReadOnly(), DateTimeOffset.UtcNow,
            $"{source.Host}:{source.Port}/{source.Database} · {source.Schema}", DescribeResults(rows));
        if (report.CanApply)
        {
            await EnsureCurrentDefinitionAsync(plan, source, sourcePassword, token);
            _verified.Add(report, new(plan.Source.Definition, plan.ReplacementDefinition, Identity(source), request.Fingerprint));
        }
        return report;
    }

    /// <summary>A paraméterezett SELECT-párt önállóan méri; egy lekérdezés hibáját a hozzá tartozó teszteredményben tartja meg.</summary>
    private async Task<RoutineCaseTestReport> MeasureSelectAsync(RoutineSqlChange change, RoutineTestCase testCase,
        IReadOnlyList<Node> values, int caseNumber, DatabaseConnectionOptions source, string password, IProgress<string>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string name = $"{testCase.Name} · SELECT {change.Number}";
        string original = change.OriginalSql, suggested = change.SuggestedSql;
        if (!change.CanTest)
            return new(name, new(ResultCheckStatus.NotChecked, change.TestBlockReason), null, change.TestBlockReason)
            { SqlNumber = change.Number, OriginalSql = original, SuggestedSql = suggested };

        var measurementId = Guid.NewGuid();
        var elapsed = Stopwatch.StartNew();
        try
        {
            original = RoutineSelectPreparation.Bind(change.Suggestion.OriginalSql, change.InputBindings, values);
            suggested = RoutineSelectPreparation.Bind(change.Suggestion.SuggestedSql, change.InputBindings, values);
            // A szigorú végrehajtó a mérés tranzakciójában ismét ellenőrzi a szintaxist és az engedélyezett műveleteket.
            RoutineSelectSafetyGuard.ValidateSyntax(original);
            RoutineSelectSafetyGuard.ValidateSyntax(suggested);
            progress?.Report($"{name}: az átírás feltételeinek ellenőrzése…");
            await CheckRewriteConditionsAsync(change, source, password, token);
            var executor = _execution ?? new PostgreSqlRewriteExecutionService(strictRoutineReads: true, change.UnqualifiedInputNames);
            var execution = await executor.RunMeasuredAsync(source, password, original, suggested, RewriteMeasurementPolicy.DefaultPairs, progress, token);
            string assessment = execution.ResultCheck.Status == ResultCheckStatus.MatchingRows && execution.ResultCheck.BothEmpty
                ? "Az eredeti és a javasolt SELECT is 0 sort adott vissza. Nincs összehasonlítható adatsor."
                : execution.Benchmark.BriefAssessment(execution.ResultCheck);
            return new(name, execution.ResultCheck, execution.Benchmark, assessment)
            { SqlNumber = change.Number, Execution = execution, OriginalSql = original, SuggestedSql = suggested };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            DiagnosticLog.Default.Write("RoutineSelect.Measure", ex, new(measurementId, DiagnosticPhase.RoutineSelect,
                elapsed.ElapsedMilliseconds, CaseNumber: caseNumber, SelectNumber: change.Number));
            string message = ex is OperationCanceledException ? "A SELECT mérése túllépte az időkorlátot." : ex.Message;
            var check = (ex as RewriteExecutionException)?.ResultCheck ?? new(ResultCheckStatus.Inconclusive, message);
            return new(name, check, null, message)
            { SqlNumber = change.Number, OriginalSql = original, SuggestedSql = suggested };
        }
    }

    /// <summary>Külön számolja a mért, egyező, üres, eltérő és nem ellenőrzött eredményeket.</summary>
    private static string DescribeResults(IReadOnlyCollection<RoutineCaseTestReport> rows)
    {
        int measured = rows.Count(row => row.Benchmark is not null);
        int matching = rows.Count(row => row.ResultsMatch && row.ResultCheck.OriginalRows is > 0);
        int empty = rows.Count(row => row.ResultsMatch && row.ResultCheck.BothEmpty);
        int different = rows.Count(row => row.ResultCheck.Status == ResultCheckStatus.Different);
        int unverified = rows.Count - matching - empty - different;
        var outcomes = new List<string>();
        if (matching > 0) outcomes.Add($"{matching} ellenőrzésnél a nem üres eredmények egyeznek");
        if (empty > 0) outcomes.Add($"{empty} ellenőrzésnél mindkét SELECT 0 sort adott vissza");
        if (different > 0) outcomes.Add($"{different} ellenőrzésnél az eredmények eltérnek");
        if (unverified > 0) outcomes.Add($"{unverified} ellenőrzésnél az eredményegyezést nem sikerült igazolni");
        return $"{measured}/{rows.Count} SELECT-mérés elkészült; {string.Join("; ", outcomes)}.";
    }

    /// <summary>Csak az itt kiadott, változatlan tervhez és kapcsolathoz tartozó sikeres jelentéssel enged egyszeri mentést.</summary>
    public async Task ApplyAsync(RoutineOptimizationPlan plan, RoutineTestReport report, DatabaseConnectionOptions sourceOptions,
        string sourcePassword, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var source = sourceOptions.Copy();
        plan = await ValidatePlanAsync(plan, source, sourcePassword, token);
        if (!report.CanApply || !_verified.TryGetValue(report, out var verified) || verified.Original != plan.Source.Definition ||
            verified.Replacement != plan.ReplacementDefinition || verified.SourceIdentity != Identity(source) || verified.RequestFingerprint != report.RequestFingerprint)
            throw new InvalidOperationException("A mentéshez előbb minden módosított SELECT ellenőrzésének és mérésének sikerülnie kell ezen a kapcsolaton.");
        await EnsureCurrentDefinitionAsync(plan, source, sourcePassword, token);
        foreach (var change in plan.Changes)
        {
            if (!change.CanTest) throw new InvalidOperationException(change.TestBlockReason);
            await RoutineSelectSafetyGuard.ValidateParameterNamesAsync(source, sourcePassword, change.Suggestion.OriginalSql,
                change.Suggestion.SuggestedSql, change.UnqualifiedInputNames, token);
            await CheckRewriteConditionsAsync(change, source, sourcePassword, token);
        }
        // A sikeres SELECT-ellenőrzés egy külön mentési kísérletet enged. Bizonytalan kimenetelű COMMIT-ot nem ismétlünk meg automatikusan.
        _verified.Remove(report);
        await _updates.ApplyAsync(source, sourcePassword, plan.Update, token);
    }

    /// <summary>Friss adatokból újragenerálja a tervet; a kézzel vagy időközben megváltozott SQL-t nem fogadja el.</summary>
    private async Task<RoutineOptimizationPlan> ValidatePlanAsync(RoutineOptimizationPlan plan, DatabaseConnectionOptions options,
        string password, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var expected = await PrepareAsync(plan.Source, options, password, token);
        if (!expected.HasChanges || expected.ReplacementDefinition != plan.ReplacementDefinition ||
            !expected.Changes.Select(ChangeIdentity).SequenceEqual(plan.Changes.Select(ChangeIdentity)))
            throw new InvalidOperationException("A módosítás terve megváltozott. Készíts új rutinelemzést.");
        // A kötéseket, alkalmassági feltételeket és metaadatokat újra előállítjuk; a felületi vagy visszaolvasott tervet nem fogadjuk el ellenőrzés nélkül.
        return expected;
    }
    private static string ChangeIdentity(RoutineSqlChange change) => $"{change.Number}\0{change.Suggestion.RuleId}\0{change.Suggestion.OriginalSql}\0{change.Suggestion.SuggestedSql}";

    /// <summary>A katalógus aktuális definícióját az előkészítéskori szöveghez hasonlítja.</summary>
    private async Task EnsureCurrentDefinitionAsync(RoutineOptimizationPlan plan, DatabaseConnectionOptions options, string password, CancellationToken token)
    {
        string? current = await _catalog.GetDefinitionAsync(options, password, plan.Source.Routine, token);
        if (current != plan.Source.Definition)
            throw new InvalidOperationException("A rutin az elemzés óta megváltozott vagy megszűnt. Töltsd be újra.");
    }
    /// <summary>Mérés és mentés előtt az összes alkalmazott átírás szükséges metaadat-feltételét újra ellenőrzi.</summary>
    private async Task CheckRewriteConditionsAsync(RoutineSqlChange change, DatabaseConnectionOptions options, string password, CancellationToken token)
    {
        var steps = change.Suggestion.AppliedSteps.Count > 0 ? change.Suggestion.AppliedSteps : new[] { change.Suggestion };
        foreach (var step in steps)
        {
            token.ThrowIfCancellationRequested();
            var check = await _metadata.CheckSuggestionMetadataAsync(step, options, password, token);
            if (check.BlocksExecution || step.MetadataRequirement is not null && check.Status != MetadataCheckStatus.Passed)
                throw new InvalidOperationException($"SELECT {change.Number}: {check.Message}");
        }
    }
    private static string Identity(DatabaseConnectionOptions options) => $"{options.Host.ToLowerInvariant()}:{options.Port}/{options.Database}/{options.Username}/{options.Schema}/{options.TlsMode}";
}
