using PgSqlParser;
using SqlPlanVisualizer.Core.Enums;
using SqlPlanVisualizer.Core.Models;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;
using System.Text.Json;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Ast;

internal static class PlanFilterExpressions
{
    /// <summary>A terv Filter szövegéből szerkezeti kulcsokat gyűjt az SQL-találatokhoz; nem feldolgozható belső tervjelölést kihagy.</summary>
    public static void Populate(PlanNode node)
    {
        if (!node.AdditionalProperties.TryGetValue("Filter", out var filter) ||
            filter.ValueKind != JsonValueKind.String)
            return;
        string? Text(string key) => node.AdditionalProperties.TryGetValue(key, out var v) &&
            v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var relation = new SqlRelationSummary
        {
            RelationName = node.RelationName ?? string.Empty,
            Alias = Text("Alias"),
            SchemaName = Text("Schema")
        };
        try
        {
            var parsed = new PostgreSqlQueryParser().Parse("SELECT 1 WHERE " + filter.GetString());
            if (parsed.Stmts.Count != 1 || parsed.Stmts[0].Stmt.SelectStmt is not SelectStmt select)
                return;
            var resolver = new AstContextResolver();
            foreach (var entry in parsed.Stmts[0].Walk())
            {
                if (resolver.GetClause(entry) != AstClause.Where ||
                    !ReferenceEquals(resolver.FindSelectContext(entry), select))
                    continue;
                var signature = ExpressionFingerprint.Read(entry.Node, relation);
                if (signature is not null)
                    node.FilterExpressionSignatures.Add(signature);
            }
        }
        catch (FormatException)
        {
            // EXPLAIN belső jelölése (például SubPlan 1) nem mindig önálló SQL.
            // Ilyenkor csak az összekapcsolás marad el; a terv továbbra is elemezhető.
        }
    }
}
