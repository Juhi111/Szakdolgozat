using PgSqlParser;
using SqlPlanVisualizer.Infrastructure.PostgreSql.Parsers;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql;

/// <summary>A csomag PL/pgSQL- és scanner API-ja az alkalmazás tokenmodelljével.</summary>
internal static class PlpgsqlNativeParser
{
    internal sealed record Token(int Start, int End, string Text, int Line);

    /// <summary>A natív parserből pontosan egy PL/pgSQL-függvényt vár, érvényes Unicode-bemenettel.</summary>
    internal static PlpgsqlFunction Parse(string definition)
    {
        PostgreSqlQueryParser.ValidateInput(definition);
        var functions = PostgreSqlQueryParser.Read(() => Parser.ParsePlpgsqlFunctions(definition));
        if (functions.Count != 1 || functions[0].Body is null)
            throw new FormatException("A PL/pgSQL parser nem adott egyetlen rutint.");
        return functions[0];
    }

    /// <summary>A scanner tokenjeihez .NET-karakterpozíciót és sorszámot rendel; a kommenteket kihagyja az illesztésből.</summary>
    internal static IReadOnlyList<Token> Scan(string sql)
    {
        PostgreSqlQueryParser.ValidateInput(sql);
        var scan = PostgreSqlQueryParser.Read(() => Parser.Scan(sql));
        var tokens = new List<Token>();
        int previousEnd = 0, line = 1;
        foreach (var token in scan.Tokens)
        {
            // A 2.x scanner már UTF-16 pozíciókat ad; az AST helyei továbbra is UTF-8 bájtpozíciók.
            int start = token.Start, end = token.End;
            line += sql.AsSpan(previousEnd, start - previousEnd).Count('\n');
            int tokenLine = line;
            string text = sql[start..end];
            line += text.AsSpan().Count('\n');
            previousEnd = end;
            if (text.StartsWith("--", StringComparison.Ordinal) || text.StartsWith("/*", StringComparison.Ordinal)) continue;
            tokens.Add(new(start, end, text, tokenLine));
        }
        return tokens;
    }
}
