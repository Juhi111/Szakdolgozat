using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql
{
    /// <summary>
    /// Az EXPLAIN JSON tartalmát végrehajtási tervekké alakítja.
    /// </summary>
    public class PostgreSqlPlanService
    {
        /// <summary>A nem kötelező JIT összidőt csak véges, nem negatív JSON-számként fogadja el.</summary>
        private static double? ReadJitTime(System.Text.Json.JsonElement? jit)
        {
            if (jit is { ValueKind: System.Text.Json.JsonValueKind.Object } value &&
                value.TryGetProperty("Timing", out var timing) && timing.ValueKind == System.Text.Json.JsonValueKind.Object &&
                timing.TryGetProperty("Total", out var total) && total.ValueKind == System.Text.Json.JsonValueKind.Number &&
                total.TryGetDouble(out double ms) && double.IsFinite(ms) && ms >= 0)
                return ms;
            return null;
        }
        private readonly PostgreSqlPlanParser _parser = new();
        private readonly PostgreSqlPlanMapper _mapper = new();

        /// <summary>
        /// Ellenőrzi a JSON-t, majd előállítja a terveket az időadataikkal együtt.
        /// </summary>
        public List<ExecutionPlan> ParsePlans(string json, PlanOrigin? origin = null)
        {
            var parsedPlans = _parser.Parse(json);
            var plans = new List<ExecutionPlan>();

            foreach (var dto in parsedPlans)
            {
                var root = _mapper.MapNode(dto.Plan!);

                plans.Add(new ExecutionPlan(plans.Count + 1, root)
                {
                    Origin = origin,
                    PlanningTime = dto.PlanningTime,
                    JitTime = ReadJitTime(dto.Jit),
                    ExecutionTime = dto.ExecutionTime
                });
            }

            return plans;
        }
    }
}
