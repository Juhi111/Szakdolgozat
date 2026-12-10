using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A módosított feltétel oszlopát oldja fel; azonos nevű másik feltételt nem használ helyette.</summary>
public static class RewriteColumnResolver
{
    public static bool RequiresTypeCheck(string ruleId) => ruleId is "DATE_TRUNC_RANGE_REWRITE" or FormattedDateRangeRewriteRule.Id or "DATE_CAST_RANGE_REWRITE" or "YEAR_RANGE_REWRITE" or "ARITHMETIC_EQUALITY_REWRITE" or "LIKE_LITERAL_REWRITE" or "BOOLEAN_CASE_REWRITE";

    public static RewriteMetadataRequirement? Resolve(string ruleId, SelectStmt select, Node predicate, ParseResult? document = null)
    {
        RewriteTypeRequirement? type = ruleId switch
        {
            "DATE_TRUNC_RANGE_REWRITE" or FormattedDateRangeRewriteRule.Id => RewriteTypeRequirement.Timestamp,
            "DATE_CAST_RANGE_REWRITE" or "YEAR_RANGE_REWRITE" => RewriteTypeRequirement.DateTimestampOrTimestampTz,
            "ARITHMETIC_EQUALITY_REWRITE" => RewriteTypeRequirement.IntegerOrNumeric,
            "LIKE_LITERAL_REWRITE" => RewriteTypeRequirement.Text,
            "BOOLEAN_CASE_REWRITE" => RewriteTypeRequirement.Boolean,
            _ => null
        };
        if (type is null)
            return null;
        var relations = new List<RangeVar>();
        var hidden = new List<string>();
        bool Visit(Node node)
        {
            if (node.RangeVar is { } r && r.Alias?.Colnames.Count is not > 0)
            {
                relations.Add(r);
                return true;
            }
            if (node.RangeSubselect is { Alias: not null } sub)
            {
                hidden.Add(sub.Alias.Aliasname);
                return true;
            }
            if (node.JoinExpr is { } join)
            {
                if (join.Alias is not null)
                {
                    hidden.Add(join.Alias.Aliasname);
                    return true;
                }
                return Visit(join.Larg) && Visit(join.Rarg);
            }
            return false;
        }
        if (!select.FromClause.All(Visit))
            return null;
        var columns = new List<ColumnRef>();
        RewriteAst.Contains(predicate, n => { if (n is ColumnRef column) columns.Add(column); return false; });
        if (columns.Count != 1 || columns[0].Fields.Any(f => f.String is null))
            return null;
        var parts = columns[0].Fields.Select(f => f.String.Sval).ToArray();
        var matches = relations.Where(relation =>
        {
            if (!string.IsNullOrEmpty(relation.Catalogname))
                return false;
            return parts.Length == 1 && relations.Count == 1 && hidden.Count == 0 ||
                parts.Length == 2 && parts[0] == (relation.Alias?.Aliasname ?? relation.Relname) ||
                parts.Length == 3 && relation.Alias is null && parts[0] == relation.Schemaname && parts[1] == relation.Relname;
        }).ToArray();
        if (matches.Length != 1 || parts.Length > 1 && hidden.Contains(parts[0]))
            return null;
        var relation = matches[0];
        // A CTE nem fizikai tábla, akkor sem, ha létezik azonos nevű tábla.
        // A szomszédos lekérdezési szinteknél is óvatosak vagyunk; a megadott sémanév egyértelmű marad.
        if (string.IsNullOrEmpty(relation.Schemaname) && document is not null &&
            RewriteAst.CteNames(document).Contains(relation.Relname))
            return null;
        string? schema = string.IsNullOrEmpty(relation.Schemaname) ? null : relation.Schemaname;
        return new(new(schema, relation.Relname, parts[^1]), type.Value);
    }
}
