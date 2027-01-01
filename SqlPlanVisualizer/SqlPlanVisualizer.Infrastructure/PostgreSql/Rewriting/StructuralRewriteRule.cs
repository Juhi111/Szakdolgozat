using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;
using SqlPlanVisualizer.Core.Models;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Metaadat nélkül igazolható szerkezeti cserék. A megosztott bemenetet soha nem módosítjuk.</summary>
public abstract class StructuralRewriteRule : PostgreSqlRewriteRule
{
    protected abstract string RuleId { get; }
    protected abstract string Title { get; }
    protected abstract string Explanation { get; }
    /// <summary>A klónozott dokumentumon végzi a szerkezeti cserét; true jelzi, hogy született módosítás.</summary>
    protected abstract bool Rewrite(ParseResult parsed);
    public override RewriteOutput Output => RewriteOutput.Automatic;
    /// <summary>Egyetlen olvasó SELECT másolatából készít új SQL-t, és szintaktikai ellenőrzés után adja vissza a javaslatot.</summary>
    public override IEnumerable<SqlRewriteSuggestion> Suggest(string sql)
    {
        ParseResult parsed;
        try { parsed = ReadInput(sql).Clone(); }
        catch (FormatException) { return []; }
        if (parsed.Stmts.Count != 1 || parsed.Stmts[0].Stmt.SelectStmt is null ||
            RewriteAst.QueryScopes(parsed).Count == 0 || !Rewrite(parsed)) return [];
        var result = Parser.Deparse(parsed);
        if (result.Error is not null || string.IsNullOrWhiteSpace(result.Value)) return [];
        RewriteAst.Parse(result.Value);
        return [new SqlRewriteSuggestion
        {
            RuleId = RuleId,
            Title = Title,
            Explanation = Explanation,
            OriginalSql = sql,
            SuggestedSql = result.Value,
            IsAlternative = Output == RewriteOutput.Alternative,
            Preconditions = "A beépített PostgreSQL-műveletek szokásos jelentését feltételezzük. Az eredményegyezést és a futásidőt külön ellenőrizd."
        }];
    }
}
