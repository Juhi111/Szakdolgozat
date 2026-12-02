using System.Text;
using System.Text.RegularExpressions;
using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>Csak megjelenítési formázás; a végrehajtott SQL és a forrásazonosítók változatlanok.</summary>
public static class SqlDisplayFormatter
{
    private static readonly Regex Tokens = new("(?<dq>\\$(?:[A-Za-z_][A-Za-z0-9_]*)?\\$)[\\s\\S]*?\\k<dq>|'(?:''|\\\\.|[^'])*'|\"(?:\"\"|[^\"])*\"|[A-Za-z_][A-Za-z0-9_$]*|[^\\s]", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    public static string Format(string sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
            return sql;
        try
        {
            string canonical = Canonical(sql);
            var tokens = Tokens.Matches(canonical).Cast<Match>().ToArray();
            var output = new StringBuilder();
            var queries = new HashSet<int>();
            var between = new HashSet<int>();
            int depth = 0, end = 0;
            for (int i = 0; i < tokens.Length; i++)
            {
                var token = tokens[i];
                string word = token.Value.ToUpperInvariant();
                string previous = i > 0 ? tokens[i - 1].Value.ToUpperInvariant() : "";
                bool closeQuery = word == ")" && queries.Contains(depth);
                if (word == ")")
                {
                    queries.Remove(depth);
                    between.Remove(depth);
                    depth = Math.Max(0, depth - 1);
                }
                if (word == "SELECT")
                    queries.Add(depth);
                bool clause = queries.Contains(depth) && word is "FROM" or "WHERE" or "HAVING" or "LIMIT" or "OFFSET" or "UNION" or "INTERSECT" or "EXCEPT" or "GROUP" or "ORDER" or "LEFT" or "RIGHT" or "FULL" or "INNER" or "CROSS" or "ON" or "WHEN" or "ELSE";
                if (word == "JOIN" && previous is not ("LEFT" or "RIGHT" or "FULL" or "INNER" or "CROSS" or "OUTER"))
                    clause = queries.Contains(depth);
                bool condition = word is "AND" or "OR";
                if (word == "BETWEEN")
                    between.Add(depth);
                if (word == "AND" && between.Remove(depth))
                    condition = false;
                bool newLine = i > 0 && (word == "SELECT" || clause || condition || closeQuery || (previous == "," && queries.Contains(depth)));
                if (newLine)
                {
                    output.AppendLine();
                    int indent = depth + (condition || previous == "," ? 1 : 0);
                    output.Append(' ', Math.Min(indent, 24) * 4);
                }
                else if (i > 0)
                    output.Append(canonical.AsSpan(end, token.Index - end));
                output.Append(token.Value);
                end = token.Index + token.Length;
                if (word == "(")
                    depth++;
            }
            string formatted = output.ToString();
            // Hibás tokenizálás vagy szóköz-módosítás esetén az eredeti szöveg marad.
            return Canonical(formatted) == canonical ? formatted : sql;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or RegexMatchTimeoutException) { return sql; }
    }
    private static string Canonical(string sql)
    {
        var result = Parser.Deparse(new PostgreSqlQueryParser().Parse(sql));
        if (result.Error is not null || result.Value is null)
            throw new FormatException("Az SQL nem formázható.");
        return result.Value;
    }
}
