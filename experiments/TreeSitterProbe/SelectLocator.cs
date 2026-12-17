using PgSqlParser;
using static TreeSitterProbe.NativeTree;

namespace TreeSitterProbe;

internal sealed record SourceSpan(int Start, int Length);
internal sealed record LocationResult(IReadOnlyList<SourceSpan> Spans, string? Rejection);

// A PL/pgSQL CST határolja a SQL-hostokat. A belső SELECT-ekhez a meglévő PostgreSQL-scanner kell.
internal static class SelectLocator
{
    internal static LocationResult Locate(string body)
    {
        var tree = NativeTree.Parse(body);
        if (tree.Error) return new([], "Tree-sitter syntax error: " + string.Join(", ", Errors(tree)));
        var all = Flatten(tree).ToArray();
        var tokens = Tokens(body);
        if (tokens.Zip(tokens.Skip(1)).Any(pair => Text(pair.First) == "#" && Text(pair.Second).Equals("variable_conflict", StringComparison.OrdinalIgnoreCase)))
            return new([], "Application policy: variable_conflict");
        bool dynamicSql = all.Any(n => n.Kind == "stmt_dynexecute" ||
            n.Kind is "stmt_return" or "for_query" && n.Children.Any(c => c.Kind == "kw_execute"));
        var spans = new List<SourceSpan>();
        Visit(tree, []);
        return new(spans.OrderBy(s => s.Start).ToArray(), null);

        string Text(SqlToken token) => body[token.Start..token.End];
        void Add(int start, int end)
        {
            var inside = tokens.Where(t => t.Start >= start && t.End <= end).ToArray();
            if (inside.Length == 0) return;
            start = inside[0].Start; end = inside[^1].End;
            if (!spans.Any(s => start < s.Start + s.Length && end > s.Start)) spans.Add(new(start, end - start));
        }
        void Visit(SyntaxNode node, IReadOnlyList<SyntaxNode> parents)
        {
            if (node.Kind == "stmt_dynexecute" || node.Kind is "stmt_return" or "for_query" && node.Children.Any(c => c.Kind == "kw_execute")) return;
            if (node.Kind == "sql_expression")
            {
                var host = tokens.Where(t => t.Start >= node.Start && t.End <= node.End).ToArray();
                if (host.Length == 0) return;
                string first = Text(host[0]).ToUpperInvariant();
                var statement = parents.FirstOrDefault(p => p.Kind.StartsWith("stmt_"));
                if (statement?.Kind == "stmt_perform") Add(statement.Start, node.End);
                else if (first is "SELECT" or "WITH" && (statement?.Kind == "stmt_execsql" ||
                    parents.Any(p => p.Kind == "for_query") || statement?.Kind == "stmt_return" && statement.Children.Any(c => c.Kind == "kw_query"))) Add(node.Start, node.End);
                else
                {
                    // Az INSERT cél és RETURNING-védelem továbbra is a PostgreSQL AST-jére épül.
                    if (first == "INSERT")
                    {
                        var parsed = Parser.Parse(body[node.Start..node.End]);
                        // PL/pgSQL RETURNING INTO is not standalone SQL; leave that host untouched.
                        if (!parsed.IsSuccess) return;
                        if (parsed.Value!.Stmts[0].Stmt.InsertStmt is { SelectStmt.SelectStmt: { ValuesLists.Count: 0 }, OnConflictClause: null, ReturningClause: null, WithClause: null })
                        {
                            int depth = 0;
                            foreach (var token in host)
                            {
                                string word = Text(token).ToUpperInvariant();
                                if (word == "(") depth++; else if (word == ")") depth--;
                                else if (depth == 0 && word is "SELECT" or "WITH") { Add(token.Start, node.End); break; }
                            }
                        }
                    }
                    if (!dynamicSql || statement?.Kind == "stmt_execsql") Nested(host);
                }
                return;
            }
            foreach (var child in node.Children) Visit(child, new[] { node }.Concat(parents).ToArray());
        }
        void Nested(SqlToken[] host)
        {
            var stack = new Stack<int>();
            var candidates = new List<(int Start, int End)>();
            for (int i = 0; i < host.Length; i++)
            {
                string word = Text(host[i]);
                if (word == "(") stack.Push(i);
                else if (word == ")" && stack.TryPop(out int opening) && opening + 1 < i && Text(host[opening + 1]).ToUpperInvariant() is "SELECT" or "WITH")
                    candidates.Add((host[opening + 1].Start, host[i - 1].End));
            }
            foreach (var candidate in candidates.OrderBy(c => c.Start).ThenByDescending(c => c.End)) Add(candidate.Start, candidate.End);
        }
    }
    private static SqlToken[] Tokens(string text) => Parser.Tokenize(text).GetValueOrThrow().Where(t => t.Kind != SqlTokenKind.Comment).ToArray();
    private static IEnumerable<SyntaxNode> Flatten(SyntaxNode n) => new[] { n }.Concat(n.Children.SelectMany(Flatten));
    private static IEnumerable<string> Errors(SyntaxNode n) => Flatten(n).Where(c => c.Kind == "ERROR").Select(c => $"{c.Start}..{c.End}");
}
