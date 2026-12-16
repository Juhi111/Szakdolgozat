using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

public abstract class PostgreSqlRewriteRule : ISqlRewriteRule
{
    // A gyári szabályok közös bemeneti AST-t olvasnak; módosítás előtt klónozni kell.
    internal Func<string, ParseResult> ReadInput { get; set; } = RewriteAst.Parse;
    public abstract RewriteOutput Output { get; }
    public abstract IReadOnlyList<SqlRewriteSuggestion> Suggest(string sql);
}
