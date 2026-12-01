using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>Separate measurable alternative; never an automatic combined optimization step.</summary>
public sealed class DistinctRowNumberRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    protected override bool IsAlternative => true;
    protected override string RuleId => "DISTINCT_ROW_NUMBER_REWRITE";
    protected override string Title => "DISTINCT helyett sorszámozás – mérhető alternatíva";
    protected override string Explanation => "A CTE minden eredeti kimeneti oszlop együttes értéke alapján képez csoportot. " +
        "A ROW_NUMBER() megszámozza a csoport sorait, a külső SELECT pedig csak az elsőt tartja meg. " +
        "A NULL értékek ismétlődéseit is összevonja; a technikai sorszám nem kerül a kimenetbe. " +
        "Nem választunk legfrissebb vagy legjobb sort: a csoporton belüli kimeneti értékek azonosak. " +
        "A WindowAgg és az esetleges rendezés többletmunkát is okozhat, ezért ez nem ígért gyorsítás. " +
        "Az eredményazonosságot és a futásidőt az eredeti DISTINCT változattal ellenőrizd.";

    protected override bool Rewrite(SelectStmt s)
    {
        if (!PlainDistinct(s) || s.FromClause[0].RangeVar is not { } relation ||
            Table(relation) is not { } table || !Projection(s, relation, table) ||
            RewriteAst.Contains(s, n => n is FuncCall or SubLink or SQLValueFunction)) return false;

        // Internal names are independent of user output aliases (including duplicates and rn).
        var columns = s.TargetList.Select(t => t.ResTarget).ToArray();
        var partition = string.Join(", ", columns.Select(c => RewriteAst.ColumnSql(c.Val)));
        var inner = string.Join(", ", columns.Select((c, i) => $"{RewriteAst.ColumnSql(c.Val)} AS \"__spv_col_{i}\""));
        var outer = string.Join(", ", columns.Select((c, i) =>
            $"\"__spv_col_{i}\" AS {Quote(string.IsNullOrEmpty(c.Name) ? c.Val.ColumnRef.Fields.Last().String.Sval : c.Name)}"));
        var replacement = RewriteAst.Parse($"WITH \"__spv_ranked\" AS (SELECT {inner}, " +
            $"pg_catalog.row_number() OVER (PARTITION BY {partition}) AS \"__spv_rn\" FROM placeholder) " +
            $"SELECT {outer} FROM \"__spv_ranked\" WHERE \"__spv_rn\" = 1").Stmts[0].Stmt.SelectStmt;
        var source = replacement.WithClause.Ctes[0].CommonTableExpr.Ctequery.SelectStmt;
        source.FromClause.Clear(); source.FromClause.Add(s.FromClause[0].Clone());
        source.WhereClause = s.WhereClause?.Clone();
        s.DistinctClause.Clear();
        s.TargetList.Clear(); s.TargetList.Add(replacement.TargetList);
        s.FromClause.Clear(); s.FromClause.Add(replacement.FromClause);
        s.WhereClause = replacement.WhereClause;
        s.WithClause = replacement.WithClause;
        return true;
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
}
