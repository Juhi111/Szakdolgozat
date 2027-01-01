using PgSqlParser;
using SqlPlanVisualizer.Core.Interfaces;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A MATERIALIZED CTE helyett külön mérhető NOT MATERIALIZED változatot ajánl.</summary>
public sealed class CteInliningRewriteRule : StructuralRewriteRule
{
    public const string Id = "CTE_INLINING_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "CTE materializálás nélkül – mérhető alternatíva";
    protected override string Explanation => "A NOT MATERIALIZED engedi, hogy a PostgreSQL a CTE-t a felhasználó lekérdezéssel együtt optimalizálja. Többszöri hivatkozásnál ismételt munkát is okozhat; PostgreSQL 12 vagy újabb szükséges.";
    public override RewriteOutput Output => RewriteOutput.Alternative;
    /// <summary>Csak egyszerű, nem rekurzív és ismert módon kiértékelhető CTE materializálási jelölését módosítja.</summary>
    protected override bool Rewrite(ParseResult parsed)
    {
        // LIMIT, ablakfüggvény vagy változó érték kiértékelése nem kerülhet új környezetbe.
        if (RewriteAst.Contains(parsed, n => n is WithClause { Recursive: true })) return false;
        bool changed = false;
        foreach (var cte in parsed.Descendants<CommonTableExpr>())
        {
            if (cte.Ctematerialized != CTEMaterialize.Always || cte.Ctequery?.SelectStmt is not { } q ||
                RewriteAst.Contains(q, n => n is FuncCall or SubLink or TypeCast or RangeFunction or RangeTableSample ||
                    n is A_Expr e && RewriteAst.Op(e) is not ("=" or "<>" or "<" or "<=" or ">" or ">=") ||
                    n is SelectStmt s && (s.LimitCount is not null || s.LimitOffset is not null || s.DistinctClause.Count > 0 || s.WindowClause.Count > 0))) continue;
            cte.Ctematerialized = CTEMaterialize.Never;
            changed = true;
        }
        return changed;
    }
}
