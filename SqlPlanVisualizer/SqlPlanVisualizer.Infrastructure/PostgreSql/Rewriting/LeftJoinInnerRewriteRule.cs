using PgSqlParser;
using SqlPlanVisualizer.Core.Models.Database;

namespace SqlPlanVisualizer.Infrastructure.PostgreSql.Rewriting;

/// <summary>A pár nélküli sort már kizáró WHERE mellett alakít LEFT JOIN-t INNER JOIN-ná.</summary>
public sealed class LeftJoinInnerRewriteRule(IEnumerable<DatabaseTableMetadata>? tables) : RelationalRewriteRule(tables)
{
    public const string Id = "LEFT_JOIN_INNER_REWRITE";
    protected override string RuleId => Id;
    protected override string Title => "A szűrés miatt belső kapcsolás is elegendő";
    protected override string Explanation => "A jobb oldali oszlop WHERE-feltétele kizárja a pár nélküli sorokat. A LEFT JOIN ezért INNER JOIN-ra cserélhető; a WHERE változatlan helyen marad.";
    /// <summary>A jobb oldali konstans összehasonlítás NULL-elutasítását igazolva csak a JOIN fajtáját cseréli.</summary>
    protected override bool Rewrite(SelectStmt query)
    {
        if (RewriteAst.Contains(query, n => n is FuncCall or SubLink || n is TypeCast cast && !RewriteAst.ParameterTypeCast(cast))) return false;
        foreach (var match in LeftJoinFilterPattern.Read(query))
        {
            var join = query.FromClause[0].JoinExpr;
            var left = join.Larg.RangeVar;
            var right = join.Rarg.RangeVar;
            if (Table(left) is not { } leftTable || Table(right) is not { } rightTable)
                continue;
            if (!EqualityColumns(join.Quals, left, right, leftTable, rightTable, out _))
                continue;
            if (Column(match.Column, right, rightTable, false) is not { TypeSchema: "pg_catalog", IsDomain: false } column ||
                column.TypeName is not ("int2" or "int4" or "int8" or "numeric" or "text" or "varchar" or "bpchar" or "uuid" or "date" or "timestamp" or "timestamptz"))
                continue;
            join.Jointype = JoinType.JoinInner;
            return true;
        }
        return false;
    }
}
