using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A PostgreSQL átírók közös szerződése: megosztott bemenet olvasása és SQL-javaslat készítése.</summary>
public abstract class PostgreSqlRewriteRule : ISqlRewriteRule
{
    // A gyári szabályok közös bemeneti AST-t olvasnak; módosítás előtt klónozni kell.
    internal Func<string, ParseResult> ReadInput { get; set; } = RewriteAst.Parse;
    public abstract RewriteOutput Output { get; }
    /// <summary>A kiinduló SQL-ből nulla vagy több javaslatot készít; a megosztott bemeneti AST-t nem módosíthatja.</summary>
    public abstract IEnumerable<SqlRewriteSuggestion> Suggest(string sql);
}
