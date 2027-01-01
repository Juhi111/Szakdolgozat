using PgSqlParser;
using PgSqlParser.Utils;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

internal sealed record SqlStatementRange(RawStmt Statement, int Start, int Length);

internal static class SqlStatementRanges
{
    /// <summary>Az AST UTF-8 pozícióit .NET-karaktertartományokká alakítja, a külső kommentek és lezáró pontosvessző nélkül.</summary>
    internal static IReadOnlyList<SqlStatementRange> Read(string sql, ParseResult? parsed = null)
    {
        var statements = (parsed ?? new PostgreSqlQueryParser().Parse(sql)).Stmts;
        var offsets = new Utf8OffsetMapper(sql);
        var tokens = PlpgsqlNativeParser.Scan(sql);
        var ranges = new List<SqlStatementRange>();
        foreach (var statement in statements)
        {
            int start = offsets.ToCharOffset(statement.StmtLocation);
            int length = statement.GetText(sql, offsets).Length;
            var inside = tokens.Where(token => token.Start >= start && token.End <= start + length && token.Text != ";").ToArray();
            if (inside.Length > 0) ranges.Add(new(statement, inside[0].Start, inside[^1].End - inside[0].Start));
        }
        return ranges;
    }
}
